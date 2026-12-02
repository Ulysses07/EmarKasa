using Kasa.Api.Data;
using Kasa.Api.Servisler;

namespace Kasa.Api;

public static class IslemEndpoints
{
    public static WebApplication MapIslemEndpoints(this WebApplication app)
    {
        // Finansal bilgiler yalnız editör ve izleyiciye açıktır.
        var api = app.MapGroup("/api").RequireAuthorization("Finans");

        // Islemler
        api.MapGet("/islemler", (DateOnly? baslangic, DateOnly? bitis, string? kanal, string? cari, string? giderTuru, IslemListeServisi svc) =>
            IslemListeServisi.GiderTuruSuzgeciGecerli(giderTuru)
                ? Results.Ok(svc.Liste(baslangic, bitis, kanal, cari, giderTuru))
                : Results.BadRequest(new { hata = GiderTuruGirdisi.SuzgecIletisi }));
        api.MapGet("/islemler/{id:int}", (int id, IslemListeServisi svc) =>
            svc.Oku(id) is { } kayit ? Results.Ok(kayit) : Results.NotFound());
        api.MapGet("/islemler/sayfa", (DateOnly? baslangic, DateOnly? bitis, string? kanal, string? cari,
            string? imlec, int? limit, string? giderTuru, IslemListeServisi svc, CancellationToken ct) =>
        {
            if (!IslemListeServisi.GiderTuruSuzgeciGecerli(giderTuru))
                return Results.BadRequest(new { hata = GiderTuruGirdisi.SuzgecIletisi });
            if (baslangic > bitis)
                return Results.BadRequest(new { hata = "Başlangıç tarihi bitiş tarihinden sonra olamaz." });
            var boyut = limit ?? IslemListeServisi.VarsayilanSayfa;
            if (boyut is < 1 or > IslemListeServisi.EnBuyukSayfa)
                return Results.BadRequest(new { hata = $"Sayfa boyutu 1 ile {IslemListeServisi.EnBuyukSayfa} arasında olmalı." });
            var okunan = string.IsNullOrEmpty(imlec) ? null : IslemListeServisi.ImleciOku(imlec);
            if (!string.IsNullOrEmpty(imlec) && okunan is null)
                return Results.BadRequest(new { hata = "Sayfa imleci geçersiz; listeyi yeniden açın." });
            return Results.Ok(svc.Sayfala(baslangic, bitis, kanal, cari, okunan, boyut, ct, giderTuru));
        });
        api.MapPost("/islemler", (IslemYazDto dto, KasaDbContext db) =>
        {
            using var transaction = db.Database.BeginTransaction();
            if (KayitGirdileri.IslemTekrari(dto, db) is { } tekrar)
                return tekrar;
            var (e, hata) = KayitGirdileri.Islem(dto, db);
            if (hata is not null)
                return hata;
            // finance-9: takipli karta eksi/sıfır gider kaynaksız alacak olurdu; iade Kredi Kartları ekranındaki akıştan girilir.
            if (FinansHesaplari.TakipliKartIadeHatasi(dto, db) is { } iade)
                return iade;
            db.Islemler.Add(e);
            db.SaveChanges();
            KayitGirdileri.IslemIstegiKaydet(dto, db, e.Id);
            // Takipli kart giderinin harcaması taksit planıyla hemen yazılır (gap-coklu-giris-cift-sayim-mutabakat-6); taksitsizde Sync'in
            // tek taksitli kaydıyla aynıdır.
            // (Takipli kartta takip başlangıcından önceki gider yukarıda reddedilir.)
            if (e.KrediKartiId is { } kart && db.TakipKartlar.Any(t => t.KrediKartiId == kart))
                FinansTakipServisi.KaynakHarcamaEkle(db, e, dto.TaksitSayisi ?? 1, dto.IlkKesimTarihi);
            FinansTakipServisi.Sync(db);
            transaction.Commit();
            return Results.Created($"/api/islemler/{e.Id}", e);
        }).RequireAuthorization("Editor");
        api.MapPut("/islemler/{id:int}", (int id, IslemYazDto dto, KasaDbContext db) =>
        {
            using var transaction = db.Database.BeginTransaction();
            if (db.HesapHareketler.Any(h => h.IslemId == id) || db.KrediTaksitOdemeler.Any(o => o.IslemId == id))
                return Results.Conflict(new { hata = "Hesap veya krediye bağlı hareket genel gider ekranından değiştirilemez." });
            if (db.AlisOdemeler.Any(o => o.IslemId == id))
                return Results.Conflict(new { hata = "Bu gider bir alışa bağlı. Kanal dağılımını Alışlar ekranından düzenleyin; ödeme tutarı ve tarihi burada değiştirilemez." });
            var e = db.Islemler.Find(id);
            if (e is null)
                return Results.NotFound();
            // contract-6: istemcinin okuduğu gider arada (başka oturum ya da dolaylı yazım) değiştiyse eski değerler geri yazılmaz.
            if (CekirdekSurum.Denetle(dto.Surum, e.Surum, CekirdekSurum.GiderIletisi) is { } eskiSurum)
                return eskiSurum;
            // gap-coklu-giris-cift-sayim-mutabakat-5: takipli kart giderinin kart harcaması ödenmemiş, iadesiz ve ekstreye bağsızsa açıklama,
            // not ve kanal düzeltilir; tarih, tutar ve kart harcamanın taksit planıdır, değişmez.
            var harcama = FinansTakipServisi.KaynakHarcama(db, id);
            if (harcama is not null)
            {
                if (dto.Tarih != e.Tarih || dto.TutarTl != e.TutarTl || dto.KrediKartiId != e.KrediKartiId)
                    return Results.Conflict(new { hata = "Kart takibindeki giderin tarihi, tutarı ve kartı değiştirilemez. Kart harcaması ödenmediyse gideri silip doğru bilgilerle yeniden girin; ödendiyse Kredi Kartları ekranında açıklamalı iade girin." });
                if (FinansTakipServisi.KaynakHarcamaEngeli(db, harcama) is { } engel)
                    return Results.Conflict(new { hata = KartGideriEngeli(engel, "değiştirilemez") });
            }
            else if (FinansTakipServisi.IslemYonetiliyor(db, e) || (dto.KrediKartiId is { } newCard && db.TakipKartlar.Any(t => t.KrediKartiId == newCard)))
                return Results.Conflict(new { hata = "Kart takibine bağlı hareket için Kredi Kartları ekranından açıklamalı iade/düzeltme girin." });
            var (gelen, hata) = KayitGirdileri.Islem(dto, db, e);
            if (hata is not null)
                return hata;
            gelen.Id = id;
            var kanalDegisti = e.Kanal != gelen.Kanal || e.KanalId != gelen.KanalId;
            db.Entry(e).CurrentValues.SetValues(gelen);
            if (harcama is not null)
            {
                // Kanal değişince harcamanın dondurulmuş payı giderle aynı kuralla yeniden yazılır (ödeme payı yoktur).
                harcama.Aciklama = e.Cari;
                if (kanalDegisti)
                    harcama.DagilimJson = FinansTakipServisi.Json(FinansTakipServisi.DonmusPaylar(db, e));
                db.TakipKartlar.Single(t => t.KrediKartiId == harcama.KrediKartiId).Surum++;
            }
            db.SaveChanges();
            transaction.Commit();
            return Results.Ok(e);
        }).RequireAuthorization("Editor");
        // Yalnız türü değiştirir (docs/specs/2026-12-02-gider-turleri.md "Türü değiştir"): tutar, kanal ve tarih sabit kalır, bu yüzden
        // ekstreden, alıştan, aylık giderden, hesaptan ya da krediden gelen (tam düzenlemesi kapalı) işlemde de çalışır. Ekstreden gelen
        // işlemin ekstre kaydı aynı kayıtta güncellenir; ekstre hafızası kullanıcının düzeltmesini öğrenir. Kilitli ay mevcut kilit kuralıyla reddedilir.
        api.MapPut("/islemler/{id:int}/gider-turu", (int id, GiderTuruYazDto dto, KasaDbContext db) =>
        {
            using var transaction = db.Database.BeginTransaction();
            var ozet = FinansHesaplari.Ozet(new { id, dto.GiderTuru, dto.Surum });
            if (dto.IstekId is { } istekId
                && FinansHesaplari.Tekrar(db, istekId, GiderTuruIstekTuru, ozet, sonuc => db.Islemler.Find(sonuc) is { } kayit
                    ? Results.Ok(kayit)
                    : AlisEndpoints.Conflict("Bu istekle değiştirilen gider sonradan silinmiş.")) is { } tekrar)
                return tekrar;
            var e = db.Islemler.Find(id);
            if (e is null)
                return Results.NotFound();
            if (CekirdekSurum.Denetle(dto.Surum, e.Surum, CekirdekSurum.GiderIletisi) is { } eskiSurum)
                return eskiSurum;
            var (tur, turHatasi) = GiderTuruGirdisi.Coz(dto.GiderTuru, e.GiderTuru, yeniKayit: false);
            if (turHatasi is not null)
            {
                var v = new GirdiDogrulama();
                v.Kontrol(false, "giderTuru", turHatasi);
                return v.Sonuc()!;
            }
            // Tek satır varsayılmaz (SingleOrDefault 500 verirdi): iptal edilmemiş her bağlı kayıt güncellenir, iptal edilmiş (geçmiş) kayıt değişmez.
            var ekstreKayitlari = db.EkstreKayitlar.Where(k => !k.Iptal && k.IslemId == id).ToList();
            e.GiderTuru = tur;
            foreach (var ekstreKaydi in ekstreKayitlari)
                ekstreKaydi.GiderTuru = tur;
            // Kaynak kuralları (ekstre ve aylık gider) bu işlemin başka yoldan değiştirilmesini engeller; yalnız tür değiştiği için geçilir.
            // Kaynak kuralı iptal edilmiş bağlı kaydı da sayar; bayrak, aktif kayıt olmasa da bağlı herhangi bir kayıtta açılır.
            db.EkstreDegisikligi = ekstreKayitlari.Count > 0 || db.EkstreKayitlar.Any(k => k.IslemId == id);
            db.AylikGiderDegisikligi = db.AylikGiderOdemeler.Any(p => p.IslemId == id);
            try
            {
                db.SaveChanges();
                if (dto.IstekId is { } kayitliIstek)
                {
                    FinansHesaplari.IstekKaydet(db, kayitliIstek, GiderTuruIstekTuru, ozet, id);
                    db.SaveChanges();
                }
            }
            finally
            {
                db.EkstreDegisikligi = false;
                db.AylikGiderDegisikligi = false;
            }
            transaction.Commit();
            return Results.Ok(e);
        }).RequireAuthorization("Editor");
        api.MapDelete("/islemler/{id:int}", (int id, int? surum, KasaDbContext db) =>
        {
            using var transaction = db.Database.BeginTransaction();
            if (db.HesapHareketler.Any(h => h.IslemId == id) || db.KrediTaksitOdemeler.Any(o => o.IslemId == id))
                return Results.Conflict(new { hata = "Hesap veya krediye bağlı hareket genel gider ekranından silinemez." });
            if (db.AlisOdemeler.Any(o => o.IslemId == id))
                return Results.Conflict(new { hata = "Alışa bağlı ödeme silinemez; alış ve kasa bağlantısı korunmalıdır." });
            var e = db.Islemler.Find(id);
            if (e is null)
                return Results.NotFound();
            if (surum is null)
                return Results.BadRequest(new { hata = "Gideri silmek için güncel sürüm gerekli. Listeyi yenileyip tekrar deneyin." });
            if (CekirdekSurum.Denetle(surum, e.Surum, CekirdekSurum.GiderIletisi) is { } eskiSurum)
                return eskiSurum;
            // gap-coklu-giris-cift-sayim-mutabakat-5: ödenmemiş, iadesiz ve ekstreye bağsız kart harcamasının gideri harcamayla birlikte kalkar
            // (harcama iptal edilir, taksitleri borçtan çıkar); diğer takipli kart giderleri için açıklamalı iade yolu kalır.
            var harcama = FinansTakipServisi.KaynakHarcama(db, id);
            if (harcama is not null)
            {
                if (FinansTakipServisi.KaynakHarcamaEngeli(db, harcama) is { } engel)
                    return Results.Conflict(new { hata = KartGideriEngeli(engel, "silinemez") });
                harcama.Iptal = true;
                harcama.IslemId = null;
                db.TakipKartlar.Single(t => t.KrediKartiId == harcama.KrediKartiId).Surum++;
                db.SaveChanges();
            }
            else if (FinansTakipServisi.IslemYonetiliyor(db, e))
                return Results.Conflict(new { hata = "Kart takibine bağlı hareket silinemez; açıklamalı iade girin." });
            db.Islemler.Remove(e);
            db.SaveChanges();
            transaction.Commit();
            return Results.NoContent();
        }).RequireAuthorization("Editor");
        return app;
    }

    private const string GiderTuruIstekTuru = "IslemGiderTuru";

    private static string KartGideriEngeli(FinansTakipServisi.HarcamaEngeli engel, string islem) => engel switch
    {
        FinansTakipServisi.HarcamaEngeli.Odendi => $"Bu kart harcaması ödendi; gideri {islem}: önceki kart ödemesinin kanal payı değişirdi. Harcama gerçekleşmediyse Kredi Kartları ekranında açıklamalı iade girin.",
        FinansTakipServisi.HarcamaEngeli.IadesiVar => $"Bu kart harcamasının iadesi var; gideri {islem}. Önce iadeyi Kredi Kartları ekranında gerekçeyle iptal edin.",
        FinansTakipServisi.HarcamaEngeli.Ekstre => $"Bu kart harcaması bir ekstre satırıyla eşleştirildi; gideri {islem}. Önce PDF İçe Aktarma bölümünden eşleştirmeyi gerekçeyle iptal edin.",
        _ => throw new ArgumentOutOfRangeException(nameof(engel), engel, null),
    };
}
