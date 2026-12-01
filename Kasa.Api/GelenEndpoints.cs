using Kasa.Api.Data;
using Kasa.Api.Denetim;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api;

public static class GelenEndpoints
{
    public static WebApplication MapGelenEndpoints(this WebApplication app)
    {
        // Finansal bilgiler yalnız editör ve izleyiciye açıktır.
        var api = app.MapGroup("/api").RequireAuthorization("Finans");

        // Yeni gelirlerde dönem+kanal başına tek satır; eski yinelenen gruplar düzenlenemez, yalnız bütün olarak silinebilir.
        api.MapGet("/gelenler", (DateOnly? donemStart, KasaDbContext db) =>
        {
            var q = db.Gelenler.AsQueryable();
            if (donemStart is { } d)
                q = q.Where(g => g.DonemStart == d);
            return q.ToList();
        });
        // Ekstre web POS komisyonunun kanallara oranının dayanağı (docs/specs/2026-12-01-webpos-komisyon-orani.md): ayın web POS toplamı.
        api.MapGet("/gelenler/webpos", (int yil, int ay, KasaDbContext db) =>
        {
            var v = new GirdiDogrulama();
            v.Kontrol(yil is >= 2000 and <= 2100, "yil", "Yıl 2000 ile 2100 arasında olmalıdır.");
            v.Kontrol(ay is >= 1 and <= 12, "ay", "Ay 1 ile 12 arasında olmalıdır.");
            return v.Sonuc() ?? Results.Ok(WebPosOranlari.Ay(db, yil, ay));
        }).RequireAuthorization("Editor");
        api.MapPut("/gelenler", (GelenUpsertDto dto, KasaDbContext db) =>
        {
            var v = new GirdiDogrulama();
            v.Tarih(dto.DonemStart, "donemStart");
            v.Para(dto.TutarTl, "tutarTl", negatifOlabilir: true);
            if (dto.WebPosTutarTl is { } girilenWebPos)
            {
                if (girilenWebPos < 0)
                    v.Kontrol(false, "webPosTutarTl", "Web POS kısmı eksi olamaz.");
                else
                    v.Para(girilenWebPos, "webPosTutarTl");
                if (girilenWebPos > 0)
                    v.Kontrol(girilenWebPos <= Math.Max(dto.TutarTl, 0), "webPosTutarTl", "Web POS kısmı dönem gelirini aşamaz.");
            }
            var kanal = v.Kanal(db, dto.Kanal, ortakOlabilir: false);
            var takipBaslangic = db.Ayarlar.Select(a => a.TakipBaslangic).First();
            v.Kontrol(dto.DonemStart >= takipBaslangic
                      && (dto.DonemStart == takipBaslangic || dto.DonemStart.Day == 1 || dto.DonemStart.DayOfWeek == DayOfWeek.Monday),
                "donemStart", "Gelir için takip başlangıcından itibaren geçerli bir dönem başlangıcı seçin.");
            if (v.Sonuc() is { } hata)
                return hata;
            if (db.Gelenler.Any(g => g.EskiYinelenenGrup && g.DonemStart == dto.DonemStart
                && (g.KanalId == kanal!.Id || g.Kanal == kanal.Ad)))
                return Results.Conflict(new { hata = "Bu dönem ve kanalda birden fazla eski gelir kaydı var. Bütün kayıtlar tutarlarıyla korunur; bu eski grup salt okunurdur. Düzeltmek için grubu silip dönem toplamını yeniden girebilirsiniz." });
            // Tek SQL ifadesi: eşzamanlı ilk girişler çift gelir kaydı üretemez. Ham SQL SaveChanges kancasından geçmez: denetim
            // olayı açıkça ve upsert'le aynı (ertelenmiş) transaction'da yazılır; yazma kilidini autocommit'teki gibi upsert alır.
            // contract-6: sürüm de burada artar. Yeni satır 1 ile eklenir: satırı görmeden (0) kaydeden istemci, arada eklenmiş satırın
            // üzerine yazamaz. Sürüm gönderilmediyse (eski istemci) koşul yoktur; son yazan kazanır.
            // Satırı sürümüyle gören istemci (Surum > 0) satır yoksa eklemez: arada başka oturum satırı sildiyse (DELETE /api/gelenler/{id})
            // eski form geliri sessizce yeniden oluşturmaz, 409 alır. Satır varsa ekleme denemesi çakışıp sürüm koşullu güncellemeye döner.
            // Gördüğü satırın kimliğini (Id) gönderen istemci yalnız o satırı günceller: silinip yeniden girilen satırın sürümü yine 1'den
            // başladığı için yalnız sürüm yetmez.
            var onceki = db.Gelenler.AsNoTracking().SingleOrDefault(g => g.DonemStart == dto.DonemStart && g.KanalId == kanal!.Id && !g.EskiYinelenenGrup);
            // Web POS kısmı SQL'de hesaplanmaz (decimal SQLite'ta metin): alan gönderilmediyse (eski istemci) mevcut değer korunur ama yeni
            // toplamı aşamaz; yeni satırda 0. Değişmez: 0 <= web POS <= max(tutar, 0).
            var webPos = dto.WebPosTutarTl ?? (onceki is null ? 0m : Math.Min(onceki.WebPosTutarTl, Math.Max(dto.TutarTl, 0)));
            using var transaction = KancaDisiOlaylar.ErteliTransaction(db);
            var affected = db.Database.ExecuteSqlInterpolated($"""
                INSERT INTO "Gelenler" ("DonemStart", "Kanal", "KanalId", "TutarTl", "WebPosTutarTl", "Surum")
                SELECT {dto.DonemStart}, {kanal!.Ad}, {kanal.Id}, {dto.TutarTl}, {webPos}, 1
                WHERE ({dto.Surum} IS NULL OR {dto.Surum} = 0) AND {dto.Id} IS NULL
                   OR EXISTS (SELECT 1 FROM "Gelenler" v WHERE v."DonemStart" = {dto.DonemStart} AND v."KanalId" = {kanal.Id} AND v."EskiYinelenenGrup" = 0)
                ON CONFLICT ("DonemStart", "KanalId") WHERE "EskiYinelenenGrup" = 0
                DO UPDATE SET "TutarTl" = excluded."TutarTl", "WebPosTutarTl" = excluded."WebPosTutarTl", "Kanal" = excluded."Kanal", "Surum" = "Gelenler"."Surum" + 1
                WHERE NOT EXISTS (SELECT 1 FROM "HesapHareketler" h WHERE h."GelenId" = "Gelenler"."Id")
                  AND ({dto.Surum} IS NULL OR "Gelenler"."Surum" = {dto.Surum})
                  AND ({dto.Id} IS NULL OR "Gelenler"."Id" = {dto.Id})
                """);
            var e = db.Gelenler.AsNoTracking().SingleOrDefault(g => g.DonemStart == dto.DonemStart && g.KanalId == kanal.Id);
            if (e is null)
                return Results.Conflict(new { hata = CekirdekSurum.GelenIletisi });
            if (affected == 0)
            {
                if (!db.HesapHareketler.Any(h => h.GelenId == e.Id))
                    return Results.Conflict(new { hata = CekirdekSurum.GelenIletisi });
                if (e.TutarTl != dto.TutarTl)
                    return Results.Conflict(new { hata = "Hesaba bağlı gelir tutarı buradan değiştirilemez." });
                if (e.WebPosTutarTl != webPos)
                    return Results.Conflict(new { hata = "Hesaba bağlı gelirin web POS kısmı buradan değiştirilemez." });
            }
            if (affected > 0)
                KancaDisiOlaylar.GelenUpsert(db, onceki, e);
            transaction.Commit();
            return Results.Ok(e);
        }).RequireAuthorization("Editor");
        api.MapDelete("/gelenler/{id:int}", (int id, [Microsoft.AspNetCore.Mvc.FromBody] GelenSilYaz dto, KasaDbContext db) => GelirSil(db, id, dto))
            .RequireAuthorization("Editor");
        return app;
    }

    /// <summary>Kanal geliri silme (docs/specs/2026-11-30-kanal-geliri-silme.md): yanlış girilen dönem geliri gerekçeyle silinir; kasa ve
    /// kanal etkisi satırdan türediği için onunla kalkar. Denetim bağlamı silinen satırı gerekçeyle yazar; kilitli dönemdeki gelir ay
    /// kilidinde (AyKilidiKurallari) reddedilir. Eski yinelenen grubun satırı yalnız grubun bütün satırlarıyla birlikte silinir: istemci
    /// gördüğü grubun kimliklerini gönderir (<see cref="GelenSilYaz.EskiGrup"/>), grup TR_Gelenler_EskiGrup_Insert tanımıyla (aynı dönem,
    /// aynı ad NOCASE ya da aynı kanal kimliği) bulunur ve birebir aynı değilse 409. Hesap hareketine bağlı gelir burada silinmez (tutarı
    /// da burada değiştirilemiyor).</summary>
    private static IResult GelirSil(KasaDbContext db, int id, GelenSilYaz dto) => FinansTakipEndpoints.Safe(() => AlisEndpoints.Mutate(db, () =>
    {
        FinansTakipEndpoints.Require(!string.IsNullOrWhiteSpace(dto.Aciklama) && dto.Aciklama.Length <= 2000, "Silme nedenini yazın.");
        using var denetim = db.Denetle(dto.Aciklama.Trim(), dto.IstekId);
        var ozet = dto.EskiGrup is { } gorulen
            ? FinansHesaplari.Ozet(new { id, dto.Aciklama, EskiGrup = gorulen.Order().ToArray() })
            : FinansHesaplari.Ozet(new { id, dto.Aciklama });
        if (FinansHesaplari.Tekrar(db, dto.IstekId, "GelenSil", ozet, _ => Results.NoContent()) is { } tekrar)
            return tekrar;
        var gelir = db.Gelenler.SingleOrDefault(g => g.Id == id);
        FinansTakipEndpoints.Require(gelir is not null, "Gelir kaydı bulunamadı.", 404);
        var silinecek = gelir!.EskiYinelenenGrup
            ? db.Gelenler.Where(g => g.EskiYinelenenGrup && g.DonemStart == gelir.DonemStart
                && (EF.Functions.Collate(g.Kanal, "NOCASE") == gelir.Kanal || (g.KanalId != null && g.KanalId == gelir.KanalId))).ToList()
            : [gelir];
        FinansTakipEndpoints.Require(!gelir.EskiYinelenenGrup
            || dto.EskiGrup is { } grup && grup.Order().SequenceEqual(silinecek.Select(g => g.Id).Order()),
            "Bu dönem ve kanalın eski gelir kayıtları değişmiş. Listeyi yenileyip tekrar deneyin.", 409);
        FinansTakipEndpoints.Require(dto.Surum == gelir.Surum, CekirdekSurum.GelenIletisi, 409);
        var kimlikler = silinecek.Select(g => (int?)g.Id).ToList();
        FinansTakipEndpoints.Require(!db.HesapHareketler.Any(h => kimlikler.Contains(h.GelenId)), "Hesap hareketine bağlı gelir buradan silinemez.", 409);
        db.Gelenler.RemoveRange(silinecek);
        FinansHesaplari.IstekKaydet(db, dto.IstekId, "GelenSil", ozet, id);
        db.SaveChanges();
        return Results.NoContent();
    }));
}
