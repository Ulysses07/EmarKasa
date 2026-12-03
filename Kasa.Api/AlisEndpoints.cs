using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Api.Denetim;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api;

public static class AlisEndpoints
{
    private const decimal TutarSiniri = 999_999_999_999.99m;

    public static WebApplication MapAlisEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/alis").RequireAuthorization("Alis");
        api.MapGet("/kanallar", (KasaDbContext db) => db.Kanallar.AsNoTracking().OrderBy(k => k.Sira)
            .Select(k => new AlisKanalDto(k.Id, k.Ad, k.Aktif)).ToList());
        api.MapGet("", (ClaimsPrincipal user, KasaDbContext db) =>
        {
            if (!Editor(user) && AliciId(user) is null)
                return Results.Forbid();
            // Bölünmüş sorgunun parçaları aynı anlık görüntüyü görür; yazma kilidi alınmaz.
            using var snapshot = db.OkumaBaslat();
            var query = Query(db).AsNoTracking();
            if (!Editor(user))
                query = query.Where(a => a.AliciId == AliciId(user));
            var kartAdlari = db.KrediKartlari.AsNoTracking().ToDictionary(k => k.Id, k => k.Ad);
            var result = query.OrderByDescending(a => a.Tarih).ThenByDescending(a => a.Id).ToList().Select(a => AlisHesaplari.ToDto(a, kartAdlari)).ToList();
            return Results.Ok(result);
        });
        api.MapPost("", (AlisYaz dto, ClaimsPrincipal user, KasaDbContext db, Microsoft.Extensions.Options.IOptionsMonitor<AliciKotaAyarlari> kota) => Mutate(db, () =>
        {
            if (!Editor(user) && AliciId(user) is null)
                return Results.Forbid();
            if (AlisOlusturmaKurallari.Once(db, dto, user, kota.CurrentValue) is { } oncekiSonuc)
                return oncekiSonuc;
            if (dto.Surum != 0)
                return Conflict("Yeni alış için sürüm 0 olmalı.");
            if (Validate(dto, db) is { } hata)
                return hata;
            var alis = new AlisEntity { AliciId = Editor(user) ? null : AliciId(user) };
            if (SetFields(db, alis, dto) is { } tedarikciHatasi)
                return tedarikciHatasi;
            db.Alislar.Add(alis);
            db.SaveChanges();
            AlisOlusturmaKurallari.Kaydet(db, dto, user, alis.Id);
            return Results.Created($"/api/alis/{alis.Id}", ReadDto(db, alis.Id));
        })).RequireRateLimiting(Auth.HizSinirlari.AlisYukleme).AddEndpointFilter(Auth.AliciAlisYuklemeSiniri.Filtre);
        api.MapPut("/{id:int}", (int id, AlisYaz dto, ClaimsPrincipal user, KasaDbContext db) => Mutate(db, () =>
        {
            var alis = Owned(db, id, user);
            if (alis is null)
                return Results.NotFound();
            if (alis.Surum != dto.Surum)
                return VersionConflict();
            if (alis.Durum == AlisDurumlari.Onaylandi || (!Editor(user) && alis.Durum != AlisDurumlari.Taslak))
                return Conflict("Bu alış düzenlenemez. Onaylı alış önce açıklamayla iade edilmelidir.");
            if (Validate(dto, db) is { } hata)
                return hata;
            if (dto.Kalemler.Sum(k => k.Tutar) < alis.Odemeler.Sum(o => o.Islem.TutarTl))
                return Conflict("Alış toplamı, kaydedilmiş ödemelerin altına indirilemez.");
            db.AlisKalemler.RemoveRange(alis.Kalemler);
            if (SetFields(db, alis, dto) is { } tedarikciHatasi)
                return tedarikciHatasi;
            alis.Surum++;
            db.SaveChanges();
            return Results.Ok(ReadDto(db, id));
        }));
        api.MapPost("/{id:int}/gonder", (int id, AlisDurumYaz dto, ClaimsPrincipal user, KasaDbContext db) => Mutate(db, () =>
        {
            var alis = Owned(db, id, user);
            if (alis is null)
                return Results.NotFound();
            if (alis.Surum != dto.Surum)
                return VersionConflict();
            if (alis.Durum != AlisDurumlari.Taslak)
                return Conflict("Yalnız taslak alış incelemeye gönderilebilir.");
            alis.Durum = AlisDurumlari.Incelemede;
            alis.Surum++;
            db.SaveChanges();
            return Results.Ok(ReadDto(db, id));
        }));
        // Onay ve iade: durum değişikliği denetim olayına notuyla (iade gerekçesi) yazılır; not verilmeyen onay önceki iade
        // gerekçesini silmez (olaylar yalnız eklenir). Geçmiş ayların kanal payı değişiyorsa ayrıca iz ve yanıt başlığı.
        api.MapPost("/{id:int}/onayla", (int id, AlisDurumYaz dto, KasaDbContext db, HttpContext http) => Mutate(db, () =>
        {
            var alis = Query(db).SingleOrDefault(a => a.Id == id);
            if (alis is null)
                return Results.NotFound();
            if (alis.Durum == AlisDurumlari.Onaylandi)
                return Results.Ok(ReadDto(db, id));
            if (alis.Surum != dto.Surum)
                return VersionConflict();
            if (alis.Durum != AlisDurumlari.Incelemede)
                return Conflict("Yalnız incelemedeki alış onaylanabilir.");
            var v = new GirdiDogrulama();
            v.Metin(dto.Not, "not", 2000, zorunlu: false);
            v.Kontrol(alis.Kalemler.Any(k => k.Tutar > 0), "kalemler", "En az bir pozitif alış kalemi gerekir.");
            v.Kontrol(alis.Kalemler.All(k => k.Dagilimlar.Sum(d => d.Tutar) == k.Tutar), "dagilimlar", "Her kalemin kanal dağılımı kalem tutarına tam eşit olmalı.");
            if (v.Sonuc() is { } hata)
                return hata;
            var once = AlisDurumEtkisi.Paylar(alis);
            var oncekiDurum = alis.Durum;
            using var denetim = db.Denetle(dto.Not);
            alis.Durum = AlisDurumlari.Onaylandi;
            alis.EditorNotu = dto.Not?.Trim();
            alis.Surum++;
            db.SaveChanges();
            AlisDurumEtkisi.Yaz(db, http, alis, oncekiDurum, once, dto.Not?.Trim());
            return Results.Ok(ReadDto(db, id));
        })).RequireAuthorization("Editor");
        api.MapPost("/{id:int}/iade", (int id, AlisDurumYaz dto, KasaDbContext db, HttpContext http) => Mutate(db, () =>
        {
            var alis = Query(db).SingleOrDefault(a => a.Id == id);
            if (alis is null)
                return Results.NotFound();
            if (alis.Surum != dto.Surum)
                return VersionConflict();
            if (alis.Durum is not (AlisDurumlari.Incelemede or AlisDurumlari.Onaylandi))
                return Conflict("Yalnız incelemedeki veya onaylı alış iade edilebilir.");
            var v = new GirdiDogrulama();
            v.Metin(dto.Not, "not", 2000);
            if (v.Sonuc() is { } hata)
                return hata;
            var once = AlisDurumEtkisi.Paylar(alis);
            var oncekiDurum = alis.Durum;
            using var denetim = db.Denetle(dto.Not);
            alis.Durum = AlisDurumlari.Taslak;
            alis.EditorNotu = dto.Not!.Trim();
            alis.Surum++;
            db.SaveChanges();
            AlisDurumEtkisi.Yaz(db, http, alis, oncekiDurum, once, dto.Not.Trim());
            return Results.Ok(ReadDto(db, id));
        })).RequireAuthorization("Editor");
        api.MapPost("/{id:int}/odemeler", (int id, AlisOdemeYaz dto, KasaDbContext db, HttpContext http) => Mutate(db, () => Pay(db, id, dto, http), OdemeCakismasi))
            .RequireAuthorization("Editor");
        // Düzeltme ve iptal açıklaması (zorunlu) değişen gider ve ödeme kayıtlarının denetim olayına gerekçe olarak yazılır.
        api.MapPut("/{id:int}/odemeler/{odemeId:int}", (int id, int odemeId, AlisOdemeDuzelt dto, KasaDbContext db) => Mutate(db, () =>
        {
            using var denetim = db.Denetle(dto.Aciklama, dto.IstekId);
            return AlisOdemeIslemleri.Duzelt(db, id, odemeId, dto);
        }, OdemeCakismasi)).RequireAuthorization("Editor");
        api.MapPost("/{id:int}/odemeler/{odemeId:int}/iptal", (int id, int odemeId, AlisOdemeIptal dto, KasaDbContext db) => Mutate(db, () =>
        {
            using var denetim = db.Denetle(dto.Aciklama, dto.IstekId);
            return AlisOdemeIslemleri.Iptal(db, id, odemeId, dto);
        }, OdemeCakismasi)).RequireAuthorization("Editor");
        api.MapDelete("/{id:int}", (int id, [Microsoft.AspNetCore.Mvc.FromBody] AlisSilYaz dto, KasaDbContext db) => Mutate(db, () => Sil(db, id, dto)))
            .RequireAuthorization("Editor");
        return app;
    }

    private const string SilmeTuru = "AlisSil";

    /// <summary>
    /// Alış silme (docs/specs/2026-11-30-alis-silme.md): yanlış girilen alış gerekçeyle silinir. Alış, kalemleri, kanal dağılımları
    /// ve belgeleri (kaldırılmışlar dahil; belge satırı alışa bağlıdır) kalkar; denetim bağlamı silinen her satırı bütün alanlarıyla
    /// ve gerekçeyle yazar. Etkin ödemesi olan alış silinmez (409): ödeme ayrı bir gider ve kasa kaydıdır, önce ödeme iptal edilir
    /// (iptal gideri, kart harcamasını ve ekstre satırının bağını kendi kurallarıyla geri alır). Ödemesi kilitli döneme düşen alışta
    /// ay kilidi iletisi döner (o ödemenin iptali de kilide takılır). Ödemesiz alışın raporlara etkisi yoktur; ekstre satırları ve
    /// bildirimler alışa yalnız ödeme gideri üzerinden bağlandığından ödemesiz alışta bağ kalmaz. Ay kilidi kuralları
    /// (<see cref="AyKilidiKurallari"/>) kayıtta ayrıca işler.
    /// </summary>
    private static IResult Sil(KasaDbContext db, int id, AlisSilYaz dto)
    {
        var gerekce = dto.Aciklama?.Trim();
        if (string.IsNullOrEmpty(gerekce))
            return Results.BadRequest(new { hata = "Silme nedenini yazın." });
        if (gerekce.Length > 2000)
            return Results.BadRequest(new { hata = "Silme nedeni en fazla 2000 karakter olabilir." });
        if (GirdiDogrulama.GecersizKarakterIletisi(gerekce) is { } gecersiz)
            return Results.BadRequest(new { hata = $"Silme nedeni: {gecersiz}" });
        using var denetim = db.Denetle(gerekce, dto.IstekId);
        var ozet = FinansHesaplari.Ozet(new { id, dto.Surum, aciklama = gerekce });
        if (FinansHesaplari.Tekrar(db, dto.IstekId, SilmeTuru, ozet, _ => Results.NoContent()) is { } tekrar)
            return tekrar;
        var alis = Query(db).SingleOrDefault(a => a.Id == id);
        if (alis is null)
            return Results.NotFound(new { hata = "Alış bulunamadı." });
        if (alis.Surum != dto.Surum)
            return VersionConflict();
        if (alis.Odemeler.Count > 0)
            return Conflict(AyKilidiKurallari.AlisKilitSiniri(db, id) is { } kilitSonu ? AyKilidiKurallari.KilitIletisi(kilitSonu)
                : "Alışın etkin ödemesi var. Silmeden önce ödemeleri iptal edin; iptal gideri ve kasa etkisini kaldırır.");
        db.Belgeler.RemoveRange(db.Belgeler.Where(b => b.AlisId == id).ToList());
        db.AlisDagilimlar.RemoveRange(alis.Kalemler.SelectMany(k => k.Dagilimlar));
        db.AlisKalemler.RemoveRange(alis.Kalemler);
        db.Alislar.Remove(alis);
        FinansHesaplari.IstekKaydet(db, dto.IstekId, SilmeTuru, ozet, id);
        db.SaveChanges();
        return Results.NoContent();
    }

    /// <summary>Tekrar edilen alış isteğinin (ödeme, düzeltme, iptal) yanıtı: güncel alış. Alış sonradan silindiyse
    /// (docs/specs/2026-11-30-alis-silme.md) ilk yanıt yeniden üretilemez; açık bir 409 döner.</summary>
    internal static IResult TekrarYaniti(KasaDbContext db, int id) => db.Alislar.Any(a => a.Id == id)
        ? Results.Ok(ReadDto(db, id))
        : Conflict("Bu istekle değiştirilen alış silinmiş. Listeyi yenileyin.");

    private static IResult Pay(KasaDbContext db, int id, AlisOdemeYaz dto, HttpContext http)
    {
        var v = new GirdiDogrulama();
        v.Kontrol(dto.IstekId != Guid.Empty, "istekId", "Tekrarları önlemek için geçerli bir istek kimliği gerekir.");
        v.Tarih(dto.Tarih, "tarih");
        v.Para(dto.Tutar, "tutar");
        v.Kontrol(dto.Tutar > 0, "tutar", "Ödeme tutarı sıfırdan büyük olmalı.");
        v.Metin(dto.Not, "not", 2000, zorunlu: false);
        v.Kontrol(dto.HesapId is null, "hesapId", "Ödeme doğrudan kanal ve genel kasaya kaydedilir; ayrı hesap seçilmez.");
        v.Kontrol(dto.MevcutIslemId is null || dto.MevcutKartHarcamaId is null, "mevcutKartHarcamaId", "Mevcut gider ile mevcut kart harcaması birlikte seçilemez.");
        // gap-coklu-giris-cift-sayim-mutabakat-6: taksit yalnız yeni takipteki kartla yeni harcamada; bağlanan kaydın planı kendisindedir.
        KayitGirdileri.TaksitKurali(v, db, dto.TaksitSayisi, dto.IlkKesimTarihi, dto.Tarih, dto.KrediKartiId, mevcutKayit: dto.MevcutIslemId is not null || dto.MevcutKartHarcamaId is not null);
        if (v.Sonuc() is { } hata)
            return hata;

        var digest = Digest(id, dto);
        var replay = db.FinansIstekler.AsNoTracking().SingleOrDefault(o => o.IstekId == dto.IstekId);
        if (replay is not null)
            return replay.Tur == "AlisOdeme" && replay.SonucId == id && replay.Ozet == digest
                ? TekrarYaniti(db, id)
                : Conflict("Bu istek kimliği farklı bir ödeme için kullanılmış.");

        var alis = Query(db).SingleOrDefault(a => a.Id == id);
        if (alis is null)
            return Results.NotFound();
        if (alis.Surum != dto.Surum)
            return VersionConflict();
        v.Kontrol(dto.Tarih >= db.Ayarlar.Select(a => a.TakipBaslangic).First(), "tarih", "Ödeme tarihi takip başlangıcından önce olamaz.");
        v.Kart(db, dto.KrediKartiId);
        if (dto.KrediKartiId is { } cardId)
            v.Kontrol(!db.TakipKartlar.Any(k => k.KrediKartiId == cardId && dto.Tarih < k.Baslangic), "tarih", "Kart harcaması kart takip başlangıcından önce olamaz.");
        // K3: kartlı yeni ödeme takipteki karta bağlanır (mevcut gider bağlamada kayıt zaten vardır).
        if (dto.MevcutIslemId is null)
            KayitGirdileri.TakipliKartKurali(v, db, dto.KrediKartiId is null ? GiderTipi.Cari : GiderTipi.KrediKarti, dto.KrediKartiId, null);
        if (v.Sonuc() is { } alanHatasi)
            return alanHatasi;
        if (alis.Odemeler.Sum(o => o.Islem.TutarTl) + dto.Tutar > alis.Kalemler.Sum(k => k.Tutar))
            return Conflict("Ödemeler alış toplamını aşamaz.");
        var once = AlisDurumEtkisi.Paylar(alis);

        IslemEntity islem;
        // Ekstreden gelmiş kayıt (banka gideri ya da gidersiz kart harcaması): bağlanınca satırın sahipliği eşleşmeye döner.
        EkstreKayitEntity? ekstreSatiri = null;
        TakipHarcamaEntity? kartHarcamasi = null;
        if (dto.MevcutIslemId is { } islemId)
        {
            var existing = db.Islemler.Include(i => i.HesapHareketi).SingleOrDefault(i => i.Id == islemId);
            if (existing is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["mevcutIslemId"] = ["Kayıtlı bir gider seçin."] });
            if (existing.Tip is not (GiderTipi.Cari or GiderTipi.KrediKarti))
                return Conflict("Yalnız cari veya kredi kartı gideri alışa bağlanabilir.");
            if (existing.Tarih != dto.Tarih || existing.TutarTl != dto.Tutar || existing.KrediKartiId != dto.KrediKartiId)
                return Conflict("Seçilen giderin tarih, tutar ve kart bilgileri ödeme ile eşleşmiyor.");
            if (db.AlisOdemeler.Any(o => o.IslemId == islemId))
                return Conflict("Bu gider zaten bir alışa bağlı.");
            if (db.KrediTaksitOdemeler.Any(o => o.IslemId == islemId))
                return Conflict("Kredi taksidi alışa bağlanamaz.");
            if (existing.HesapHareketi is { } h && dto.HesapId != h.HesapId)
                return Conflict("Giderin bağlı olduğu hesap ödeme hesabıyla eşleşmiyor.");
            ekstreSatiri = db.EkstreKayitlar.SingleOrDefault(k => k.IslemId == islemId && !k.Iptal);
            if (ekstreSatiri is { IslemTuru: not EkstreIslemTurleri.Gider })
                return Conflict("Ekstreden alınan bu kayıt alışa bağlanamaz. PDF İçe Aktarma bölümünden düzeltin.");
            islem = existing;
            islem.GiderTuru ??= GiderTurleri.Tedarikci; // türü boş gider alışa bağlanınca tedarikçi ödemesi olur; dolu tür korunur
            // Bağlanan gider önce kendi kanalına (ekstre giderinde satırın dağılımına) yazılıydı; bağlama onu alışın paylarına
            // (ya da dağılım beklemeye) taşır.
            once[existing.Id] = ekstreSatiri is null ? AlisDurumEtkisi.Gider(existing) : AlisDurumEtkisi.EkstreGideri(existing, ekstreSatiri);
        }
        else if (dto.MevcutKartHarcamaId is { } harcamaId)
        {
            // Ters sıra (gap-coklu-giris-cift-sayim-mutabakat-1): kart harcaması ekstreden (ya da elle) gidersiz girilmiş, alış ödemesi
            // sonra kaydediliyor. İkinci harcama üretilmez: ödemenin gideri oluşturulup bu harcamaya bağlanır (Sync onu bilinen sayar).
            var charge = db.TakipHarcamalar.SingleOrDefault(x => x.Id == harcamaId);
            if (charge is null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["mevcutKartHarcamaId"] = ["Kayıtlı bir kart harcaması seçin."] });
            if (charge.KrediKartiId != dto.KrediKartiId || charge.Iptal || charge.IslemId is not null || charge.KaynakHarcamaId is not null
                || charge.Tutar <= 0 || charge.Tutar != dto.Tutar || charge.Tarih != dto.Tarih)
                return Conflict("Seçilen kart harcaması ödeme ile eşleşmiyor: aynı kartın, gidere bağlı olmayan ve tarihi ile tutarı ödemeyle aynı harcaması seçilmeli.");
            if (charge.KasadaOncedenSayilanTutar > 0 || charge.Aciklama == KartGecisHesabi.DevirAciklamasi)
                return Conflict("Eski borç devri alışa bağlanamaz.");
            if (db.TakipHarcamalar.Any(x => x.KaynakHarcamaId == charge.Id && !x.Iptal))
                return Conflict("İadesi bulunan kart harcaması alışa bağlanamaz.");
            kartHarcamasi = charge;
            ekstreSatiri = db.EkstreKayitlar.SingleOrDefault(k => k.KartHarcamaId == charge.Id && !k.Iptal);
            islem = new IslemEntity
            {
                Tarih = charge.Tarih,
                Cari = alis.Tedarikci,
                TutarTl = dto.Tutar,
                Kanal = KanalEtiketleri.DagilimBekliyor,
                KanalId = null,
                Tip = GiderTipi.KrediKarti,
                GiderTuru = GiderTurleri.Tedarikci,
                KrediKartiId = charge.KrediKartiId,
                Not = dto.Not?.Trim()
            };
        }
        else
        {
            islem = new IslemEntity
            {
                Tarih = dto.Tarih,
                Cari = alis.Tedarikci,
                TutarTl = dto.Tutar,
                Kanal = KanalEtiketleri.DagilimBekliyor,
                KanalId = null,
                Tip = dto.KrediKartiId is null ? GiderTipi.Cari : GiderTipi.KrediKarti,
                GiderTuru = GiderTurleri.Tedarikci,
                KrediKartiId = dto.KrediKartiId,
                Not = dto.Not?.Trim()
            };
        }
        using var denetim = db.Denetle(null, dto.IstekId);
        if (ekstreSatiri is not null)
        {
            // Satır kaydını alışa devreder: sahiplik sütunu boşalır, satır eşleşmeye döner. Ayrı kaydedilir: ekstre kaynak kuralı
            // (EkstreKaynakKurallari) alış bağını artık ekstre sahipli kayda yapılmış görmez. Ödeme alıştan ayrılınca sahiplik geri
            // yazılır (AlisOdemeIslemleri.Iptal).
            db.EkstreDegisikligi = true;
            try
            {
                if (kartHarcamasi is null)
                { ekstreSatiri.IslemId = null; ekstreSatiri.EslesmeTuru = EslesmeTurleri.Gider; ekstreSatiri.EslesmeId = islem.Id; }
                else
                { ekstreSatiri.KartHarcamaId = null; ekstreSatiri.EslesmeTuru = EslesmeTurleri.KartHarcama; ekstreSatiri.EslesmeId = kartHarcamasi.Id; }
                db.SaveChanges();
            }
            finally { db.EkstreDegisikligi = false; }
        }
        alis.Odemeler.Add(new AlisOdemeEntity { Islem = islem, IstekId = dto.IstekId, IstekOzeti = digest });
        FinansHesaplari.IstekKaydet(db, dto.IstekId, "AlisOdeme", digest, id);
        alis.Surum++;
        db.SaveChanges();
        if (kartHarcamasi is not null)
        {
            kartHarcamasi.IslemId = islem.Id;
            db.TakipKartlar.Single(t => t.KrediKartiId == kartHarcamasi.KrediKartiId).Surum++;
            db.SaveChanges();
            once[islem.Id] = AlisDurumEtkisi.KartHarcamasi(islem.Id, kartHarcamasi);
        }
        else if (dto.MevcutIslemId is null && dto.KrediKartiId is { } kart && db.TakipKartlar.Any(t => t.KrediKartiId == kart))
        {
            // Yeni takipli kart ödemesinin harcaması taksit planıyla hemen yazılır (Sync onu bilinen sayar); taksitsizde Sync'in
            // tek taksitli kaydıyla aynıdır.
            FinansTakipServisi.KaynakHarcamaEkle(db, islem, dto.TaksitSayisi ?? 1, dto.IlkKesimTarihi);
            db.SaveChanges();
        }
        FinansTakipServisi.Sync(db);
        AlisDurumEtkisi.Yaz(db, http, alis, alis.Durum, once, null);
        return Results.Ok(ReadDto(db, id));
    }

    private static IResult? Validate(AlisYaz dto, KasaDbContext db)
    {
        var v = new GirdiDogrulama();
        v.Tarih(dto.Tarih, "tarih");
        v.Metin(dto.Tedarikci, "tedarikci");
        v.Metin(dto.Not, "not", 2000, zorunlu: false);
        v.Kontrol(dto.TedarikciId is null, "tedarikciId", "Cari kartı tutulmaz; ödeme yapılan yeri açıklama olarak yazın.");
        v.Kontrol(dto.Vade is null, "vade", "Vade takibi ERP12'de tutulur.");
        v.Kontrol(dto.Kalemler is not null && dto.Kalemler.Count <= 100, "kalemler", "Kalem listesi zorunludur ve en fazla 100 kalem içerebilir.");
        if (v.Sonuc() is { } erkenHata)
            return erkenHata;
        var channelIds = db.Kanallar.Select(k => k.Id).ToHashSet();
        decimal total = 0;
        for (var i = 0; i < dto.Kalemler!.Count; i++)
        {
            var line = dto.Kalemler[i];
            if (line is null)
            { v.Kontrol(false, $"kalemler[{i}]", "Kalem boş olamaz."); continue; }
            var key = $"kalemler[{i}]";
            v.Metin(line.Aciklama, key + ".aciklama", 500);
            v.Para(line.Tutar, key + ".tutar");
            v.Kontrol(line.Miktar is null && line.BirimFiyat is null, key + ".tutar", "Kasa dağılımı için mal açıklaması ve toplam tutarı girin.");
            if (line.Tutar >= 0 && line.Tutar <= TutarSiniri)
                total += line.Tutar;
            v.Kontrol(line.Dagilimlar is not null && line.Dagilimlar.Count <= 100, key + ".dagilimlar", "Dağılım listesi zorunludur ve en fazla 100 kanal içerebilir.");
            if (line.Dagilimlar is null || line.Dagilimlar.Count > 100)
                continue;
            var selected = new HashSet<int>();
            for (var j = 0; j < line.Dagilimlar.Count; j++)
            {
                var part = line.Dagilimlar[j];
                if (part is null)
                { v.Kontrol(false, key + ".dagilimlar", "Dağılım boş olamaz."); continue; }
                v.Kontrol(channelIds.Contains(part.KanalId), key + $".dagilimlar[{j}].kanalId", "Kayıtlı bir kanal seçin.");
                v.Kontrol(selected.Add(part.KanalId), key + ".dagilimlar", "Aynı kanal bir kalemde birden fazla seçilemez.");
                v.Para(part.Tutar, key + $".dagilimlar[{j}].tutar");
            }
        }
        v.Para(total, "toplam");
        return v.Sonuc();
    }

    private static IResult? SetFields(KasaDbContext db, AlisEntity alis, AlisYaz dto)
    {
        // Firma adı yalnız hareket açıklamasıdır; ERP12'den bağımsız cari kartı üretilmez.
        alis.Tarih = dto.Tarih;
        alis.Tedarikci = dto.Tedarikci.Trim();
        alis.Not = dto.Not?.Trim();
        alis.Kalemler = dto.Kalemler.Select(k => new AlisKalemEntity
        {
            Aciklama = k.Aciklama.Trim(),
            Tutar = k.Tutar,
            Miktar = k.Miktar,
            BirimFiyat = k.BirimFiyat,
            Dagilimlar = k.Dagilimlar.Select(d => new AlisDagilimEntity { KanalId = d.KanalId, Tutar = d.Tutar }).ToList()
        }).ToList();
        return null;
    }

    internal static IQueryable<AlisEntity> Query(KasaDbContext db) => db.Alislar.Include(a => a.AliciKaydi).Include(a => a.Kalemler).ThenInclude(k => k.Dagilimlar).ThenInclude(d => d.KanalKaydi)
        .Include(a => a.Odemeler).ThenInclude(o => o.Islem).ThenInclude(i => i.HesapHareketi).AsSplitQuery();

    private static AlisEntity? Owned(KasaDbContext db, int id, ClaimsPrincipal user) =>
        Query(db).SingleOrDefault(a => a.Id == id && (Editor(user) || (a.AliciId != null && a.AliciId == AliciId(user))));
    private static bool Editor(ClaimsPrincipal user) => user.IsInRole("editor");
    private static int? AliciId(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue("alici_id"), out var id) && id > 0 ? id : null;
    internal static AlisDto ReadDto(KasaDbContext db, int id) => AlisHesaplari.ToDto(Query(db).AsNoTracking().Single(a => a.Id == id),
        db.KrediKartlari.AsNoTracking().ToDictionary(k => k.Id, k => k.Ad));
    internal static IResult Conflict(string message) => Results.Conflict(new { hata = message });
    private static IResult VersionConflict() => Conflict("Alış başka bir işlemle değişti. Listeyi yenileyip tekrar deneyin.");
    // Ödeme uçlarında UNIQUE çakışması: aynı istek kimliği ya da gider aynı anda başka bir ödemeyle kaydedildi.
    private const string OdemeCakismasi = "Ödeme aynı anda başka bir işlemle kaydedilmiş. Listeyi yenileyip tekrar deneyin.";

    /// <summary>Salt okunur uç: işlem tutarlı okuma anlık görüntüsünde (DEFERRED, yazmaya kapalı) çalışır; yazma kilidi
    /// almaz. Veritabanı hatası (ör. meşgul veritabanı → 503) <see cref="VeritabaniHataSiniflandirici"/> ile yanıtlanır.</summary>
    internal static IResult Oku(KasaDbContext db, Func<IResult> action)
    {
        try
        {
            using var snapshot = db.OkumaBaslat();
            return action();
        }
        catch (Exception e) when (VeritabaniHataSiniflandirici.Siniflandir(e) is { } hata) { return new VeritabaniHataSonucu(hata, e); }
    }

    /// <summary>Yazma ucu: işlem tek yazma transaction'ında çalışır; 400 ve üstü sonuç geri alınır. Veritabanı hatası genel
    /// kuralla (<see cref="VeritabaniHataSiniflandirici"/>) yanıtlanır ve loglanır: kilit beklemesi 503 + Retry-After, UNIQUE ve
    /// sürüm çakışması 409, kodun doğrulamadığı bütünlük hatası (FK, CHECK) 500. <paramref name="cakismaIletisi"/> UNIQUE
    /// çakışmasında bağlama özgü iletidir (ör. aynı anda kaydedilen ödeme); verilmezse genel ileti kullanılır.</summary>
    internal static IResult Mutate(KasaDbContext db, Func<IResult> action, string? cakismaIletisi = null)
    {
        try
        {
            // SQLite'ın normal transaction'ı BEGIN IMMEDIATE kullanır: başlık ve
            // ödeme toplamı aynı yazma kilidi altında okunur; Surum ayrıca EF token'ıdır.
            using var transaction = db.Database.BeginTransaction();
            var result = action();
            if (result is IStatusCodeHttpResult status && status.StatusCode >= 400)
                return result;
            transaction.Commit();
            return result;
        }
        catch (Exception e) when (VeritabaniHataSiniflandirici.Siniflandir(e, cakismaIletisi) is { } hata) { return new VeritabaniHataSonucu(hata, e); }
    }

    private static string Digest(int alisId, AlisOdemeYaz dto)
    {
        var payload = JsonSerializer.Serialize(new
        {
            alisId,
            tarih = dto.Tarih.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            tutar = dto.Tutar.ToString("0.00", CultureInfo.InvariantCulture),
            dto.KrediKartiId,
            dto.MevcutIslemId,
            not = dto.Not?.Trim()
        });
        if (dto.HesapId is { } hesap)
            payload += "|hesap:" + hesap.ToString(CultureInfo.InvariantCulture);
        // Sonradan eklenen alan yalnız doluyken eklenir: eski isteklerin özeti değişmez.
        if (dto.MevcutKartHarcamaId is { } harcama)
            payload += "|kartHarcama:" + harcama.ToString(CultureInfo.InvariantCulture);
        if (dto.TaksitSayisi is { } taksit)
            payload += "|taksit:" + taksit.ToString(CultureInfo.InvariantCulture);
        if (dto.IlkKesimTarihi is { } ilkKesim)
            payload += "|ilkKesim:" + ilkKesim.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}
