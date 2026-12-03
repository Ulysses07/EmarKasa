using System.Collections.Concurrent;
using System.Globalization;
using Kasa.Api.Data;
using Kasa.Api.Denetim;
using Kasa.Api.Servisler;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api;

public record AylikGiderSablonYaz(Guid IstekId, int Surum, string Ad, string Tur, decimal Tutar, int OdemeGunu, string DagilimTuru, IReadOnlyList<KanalPayYaz> Dagilimlar, DateOnly GecerliAy, bool Aktif = true);
public record AylikGiderSablonDto(int Id, int Surum, string Ad, string Tur, decimal Tutar, int OdemeGunu, string DagilimTuru, IReadOnlyList<TakipKanalPayi> Dagilimlar, DateOnly GecerliAy, bool Aktif);
/// <summary>Ayın aylık giderleri. <paramref name="Kayitlar"/>: şablon başına plan ya da ödenmiş satır (toplamlar bunlardandır).
/// <paramref name="Iptaller"/>: o aya ait iptal edilmiş ödemeler ('Iptal'; gerekçe ve iptal anıyla), toplamlara girmez; iptal
/// edilen ödemenin planı <paramref name="Kayitlar"/>'da yeniden 'Planlandi' olur.</summary>
public record AylikGiderAyDto(int Yil, int Ay, decimal PlanlananToplam, decimal OdenenToplam, IReadOnlyList<AylikGiderSatirDto> Kayitlar, IReadOnlyList<AylikGiderSatirDto> Iptaller);
/// <summary><paramref name="IptalAciklamasi"/> ve <paramref name="IptalZamani"/> yalnız 'Iptal' satırda doludur; iptal anı denetim
/// izinden okunur, sürüm öncesi iptalde bilinmez (null).</summary>
public record AylikGiderSatirDto(int SablonId, int SablonSurum, string Ad, string Tur, decimal Tutar, DateOnly PlanlananTarih, string DagilimTuru, IReadOnlyList<TakipKanalPayi> Dagilimlar, string Durum, int? OdemeId = null, DateOnly? OdemeTarihi = null, int? IslemId = null, string? IptalAciklamasi = null, DateTimeOffset? IptalZamani = null);
/// <summary>Aylık gider ödemesi. Aynı tutarda ±3 günlük benzer kayıt varsa ödeme uyarısız kaydedilmez: hiçbir şey yazılmaz ve
/// 409 <c>{ hata, benzerler }</c> döner. <paramref name="BenzerOnay"/> onayın biçimidir: true ise kullanıcı benzer kayıtları
/// görüp ayrı ödeme olduğunu onaylamıştır; false ise (açık protokol) benzer kayıt her istekte 409 alır. Alanı göndermeyen
/// istemcide (null; bugünkü web ve MAUI) onay aynı isteğin değiştirilmeden yeniden gönderilmesidir: iki istemci de 'hata'
/// iletisini ödeme formunda gösterir ve değişmeyen gövdeye aynı istek kimliğini verir (bkz. <see cref="AylikGiderEndpoints.BenzerUyarilari"/>).
/// Alan istek özetine girmez: reddedilen isteğin kimliği onaylı istekte, başarılı isteğin kimliği tekrarında kullanılabilir.</summary>
public record AylikGiderOdemeYaz(Guid IstekId, int Surum, int Yil, int Ay, DateOnly Tarih, string? Not = null, bool? BenzerOnay = null);
public record AylikGiderIptalYaz(Guid IstekId, string Aciklama);
/// <summary>Aylık gider şablonu silme (docs/specs/2026-11-30-aylik-gider-sablonu-silme.md): <paramref name="Surum"/> şablonun sürümü,
/// <paramref name="Aciklama"/> zorunlu gerekçe (denetim kaydına yazılır).</summary>
public record AylikGiderSablonSilYaz(Guid IstekId, int Surum, string Aciklama);

public static class AylikGiderEndpoints
{
    public static WebApplication MapAylikGiderEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/aylik-giderler").RequireAuthorization("Finans");
        // Okumalar salt okunur anlık görüntüde çalışır: yazma kilidi almaz, yazanı bekletmez (bkz. Oku).
        api.MapGet("/sablonlar", (KasaDbContext db) => Oku(db, () => Results.Ok(db.AylikGiderRevizyonlar.AsNoTracking().ToList()
            .GroupBy(r => r.SablonId).Select(g => Template(db, g.MaxBy(r => r.Surum)!)).OrderBy(r => r.Ad).ToList())));
        api.MapPost("/sablonlar", (AylikGiderSablonYaz dto, KasaDbContext db) => SaveTemplate(db, 0, dto)).RequireAuthorization("Editor");
        api.MapPut("/sablonlar/{id:int}", (int id, AylikGiderSablonYaz dto, KasaDbContext db) => SaveTemplate(db, id, dto)).RequireAuthorization("Editor");
        api.MapDelete("/sablonlar/{id:int}", (int id, [Microsoft.AspNetCore.Mvc.FromBody] AylikGiderSablonSilYaz dto, KasaDbContext db) => SablonSil(db, id, dto))
            .RequireAuthorization("Editor");
        api.MapGet("", (int yil, int ay, KasaDbContext db) => Oku(db, () =>
        {
            if (GirdiDogrulama.RaporAyi(yil, ay) is { } hata)
                return hata;
            var month = Month(yil, ay);
            var rows = AySatirlari(db, yil, ay);
            // İptal edilen ödemeler plan satırından ayrı listelenir (gerekçe ve iptal anıyla); toplamlara girmez.
            var cancelled = db.AylikGiderOdemeler.AsNoTracking().Where(p => p.Ay == month && p.Iptal).OrderBy(p => p.Tarih).ThenBy(p => p.Id).ToList();
            var cancelTimes = DenetimOkuma.IptalAnlari<AylikGiderOdemeEntity>(db, cancelled.Select(p => p.Id).ToList());
            return Results.Ok(new AylikGiderAyDto(yil, ay, rows.Sum(r => r.Tutar), rows.Where(r => r.Durum == AylikGiderDurumlari.Odendi).Sum(r => r.Tutar), rows,
                cancelled.Select(p => Paid(db, p, cancelTimes)).ToList()));
        }));
        // Uygulama başına tek defter: benzer kayıt uyarısı verilmiş, onayı beklenen istekler (BenzerOnay alanını göndermeyen istemci).
        var uyarilar = new BenzerUyarilari();
        api.MapPost("/{sablonId:int}/ode", (int sablonId, AylikGiderOdemeYaz dto, KasaDbContext db, TimeProvider saat) => Run(db, () =>
        {
            var digest = FinansHesaplari.Ozet(new { sablonId, dto.Yil, dto.Ay, dto.Tarih, dto.Not });
            if (FinansHesaplari.Tekrar(db, dto.IstekId, "AylikGiderOdeme", digest, id => OdemeTekrari(db, id)) is { } replay)
                return replay;
            var month = Month(dto.Yil, dto.Ay);
            var revision = Revisions(db, month).SingleOrDefault(r => r.SablonId == sablonId);
            Need(revision is not null && revision.Aktif, "Bu ay için aktif şablon bulunamadı.", 404);
            Need(revision!.Surum == dto.Surum, "Şablon değişmiş. Ay listesini yenileyin.", 409);
            Need(!db.AylikGiderOdemeler.Any(p => p.SablonId == sablonId && p.Ay == month && !p.Iptal), "Bu şablonun bu aya ait ödemesi zaten kayıtlı.", 409);
            Need(dto.Tarih >= db.Ayarlar.Select(a => a.TakipBaslangic).First() && dto.Tarih <= FinansTakipServisi.Bugun, "Ödeme tarihi takip başlangıcı ile bugün arasında olmalı.");
            Need(dto.Tarih >= month, "Ödeme plan ayından önce olamaz.");
            Need((dto.Not?.Length ?? 0) <= 2000, "Not en fazla 2000 karakter olabilir.");
            KontrolKarakteri(dto.Not, "Not");
            AyKilidiKurallari.TarihAcik(db, month);
            AyKilidiKurallari.TarihAcik(db, dto.Tarih);
            var shares = FinansTakipServisi.Adlandir(db, FinansTakipServisi.Read<KanalPayYaz>(revision.DagilimJson));
            if (dto.BenzerOnay != true && Benzerler(db, dto, digest, revision, shares, uyarilar, saat.GetUtcNow()) is { } similar)
                return similar;
            var expense = new IslemEntity
            {
                Tarih = dto.Tarih,
                Cari = revision.Ad,
                TutarTl = revision.Tutar,
                Tip = GiderTipi.SabitGider,
                GiderTuru = SablonGiderTuru(revision.Tur),
                KanalId = shares.Count == 1 ? shares[0].KanalId : null,
                Kanal = shares.Count == 0 ? KanalEtiketleri.GenelKasa : string.Join(" / ", shares.Select(s => s.Kanal)),
                Not = dto.Not?.Trim()
            };
            db.Islemler.Add(expense);
            db.SaveChanges();
            var payment = new AylikGiderOdemeEntity { SablonId = sablonId, RevizyonId = revision.Id, Ay = month, Tarih = dto.Tarih, Tutar = revision.Tutar, IslemId = expense.Id };
            db.AylikGiderOdemeler.Add(payment);
            db.SaveChanges();
            FinansHesaplari.IstekKaydet(db, dto.IstekId, "AylikGiderOdeme", digest, payment.Id);
            db.SaveChanges();
            return Results.Ok(Paid(db, payment));
        })).RequireAuthorization("Editor");
        api.MapPost("/odemeler/{odemeId:int}/iptal", (int odemeId, AylikGiderIptalYaz dto, KasaDbContext db) => Run(db, () =>
        {
            Text(dto.Aciklama);
            KontrolKarakteri(dto.Aciklama, "İptal gerekçesi");
            var digest = FinansHesaplari.Ozet(new { odemeId, dto.Aciklama });
            if (FinansHesaplari.Tekrar(db, dto.IstekId, "AylikGiderIptal", digest, id => OdemeTekrari(db, id)) is { } replay)
                return replay;
            var p = db.AylikGiderOdemeler.SingleOrDefault(p => p.Id == odemeId);
            Need(p is not null, "Ödeme bulunamadı.", 404);
            Need(!p!.Iptal, "Ödeme zaten iptal edilmiş.", 409);
            AyKilidiKurallari.TarihAcik(db, p.Tarih);
            AyKilidiKurallari.TarihAcik(db, p.Ay);
            db.AylikGiderDegisikligi = true;
            if (p.IslemId is { } expenseId)
                db.Islemler.Remove(db.Islemler.Single(i => i.Id == expenseId));
            p.IslemId = null;
            p.Iptal = true;
            p.IptalAciklamasi = dto.Aciklama.Trim();
            FinansHesaplari.IstekKaydet(db, dto.IstekId, "AylikGiderIptal", digest, p.Id);
            db.SaveChanges();
            return Results.Ok(Paid(db, p));
        })).RequireAuthorization("Editor");
        return app;
    }

    private static IResult SaveTemplate(KasaDbContext db, int id, AylikGiderSablonYaz d) => Run(db, () =>
    {
        var digest = FinansHesaplari.Ozet(new { id, d.Ad, d.Tur, d.Tutar, d.OdemeGunu, d.DagilimTuru, d.Dagilimlar, d.GecerliAy, d.Aktif });
        if (FinansHesaplari.Tekrar(db, d.IstekId, "AylikGiderSablon", digest, key => db.AylikGiderRevizyonlar.Where(r => r.SablonId == key).OrderByDescending(r => r.Surum).FirstOrDefault() is { } son
            ? Results.Ok(Template(db, son)) : SablonSilinmis()) is { } replay)
            return replay;
        Text(d.Ad);
        KontrolKarakteri(d.Ad, "Gider adı");
        Need(d.Tur is "Kira" or "Maas" or "Fatura" or "Diger", "Geçerli gider türü seçin.");
        Need(d.Tutar > 0 && d.Tutar <= 999_999_999_999.99m && decimal.Round(d.Tutar, 2) == d.Tutar, "Pozitif, kuruş hassasiyetinde tutar girin.");
        Need(d.OdemeGunu is >= 1 and <= 31, "Ödeme günü 1–31 olmalı.");
        // Geçerlilik ayı kayıt tarihi penceresiyle sınırlı (yazım hatalı uzak yıl planı sessizce görünmez kılardı);
        // planın aylık satırları bu aydan sonra her ay için türetilir, pencereye bağlı değildir.
        var today = FinansTakipServisi.Bugun;
        var current = new DateOnly(today.Year, today.Month, 1);
        var last = GirdiDogrulama.EnGecTarih(today);
        Need(d.GecerliAy.Day == 1 && d.GecerliAy >= current && d.GecerliAy <= last, $"Geçerlilik cari ay ile {last:MM.yyyy} arasında bir ayın ilk günü olmalı.");
        Need(d.DagilimTuru is DagilimBicimleri.Genel or DagilimBicimleri.Esit or DagilimBicimleri.Ozel, "Geçerli dağılım türü seçin.");
        Need(d.Dagilimlar is not null && d.Dagilimlar.Count <= 100 && d.Dagilimlar.All(p => p is not null), "En fazla 100 kanal seçin.");
        var parts = d.Dagilimlar!;
        var ids = parts.Select(p => p.KanalId).ToList();
        Need(ids.Distinct().Count() == ids.Count && db.Kanallar.Count(k => ids.Contains(k.Id)) == ids.Count, "Kayıtlı ve tekil kanallar seçin.");
        Need(d.DagilimTuru == DagilimBicimleri.Genel ? parts.Count == 0 : parts.Count > 0, "Genel giderde kanal seçmeyin; diğer türlerde kanal seçin.");
        List<KanalPayYaz> shares = [];
        if (d.DagilimTuru == DagilimBicimleri.Esit)
            shares = FinansTakipServisi.EsitPaylar(ids, d.Tutar);
        if (d.DagilimTuru == DagilimBicimleri.Ozel)
        {
            Need(parts.All(p => p.Tutar > 0 && p.Tutar <= d.Tutar && decimal.Round(p.Tutar, 2) == p.Tutar) && parts.Sum(p => p.Tutar) == d.Tutar, "Kanal tutarları pozitif ve toplamı gider tutarına eşit olmalı.");
            shares = parts.OrderBy(p => p.KanalId).ToList();
        }
        AylikGiderSablonEntity template;
        if (id == 0)
        { Need(d.Surum == 0, "Yeni şablon sürümü 0 olmalı."); template = new(); db.AylikGiderSablonlar.Add(template); db.SaveChanges(); }
        else
        {
            template = db.AylikGiderSablonlar.SingleOrDefault(s => s.Id == id)!;
            Need(template is not null, "Şablon bulunamadı.", 404);
            Need(template.Surum == d.Surum, "Şablon değişmiş. Yenileyin.", 409);
            Need(!db.AylikGiderRevizyonlar.Any(r => r.SablonId == id && r.GecerliAy > d.GecerliAy), "Yeni sürüm son planlanan geçerlilik ayından önce olamaz.");
            template.Surum++;
        }
        var revision = new AylikGiderRevizyonEntity
        {
            SablonId = template.Id,
            Surum = template.Surum,
            Ad = d.Ad.Trim(),
            Tur = d.Tur,
            Tutar = d.Tutar,
            OdemeGunu = d.OdemeGunu,
            GecerliAy = d.GecerliAy,
            DagilimTuru = d.DagilimTuru,
            DagilimJson = FinansTakipServisi.Json(shares),
            Aktif = d.Aktif
        };
        db.AylikGiderRevizyonlar.Add(revision);
        FinansHesaplari.IstekKaydet(db, d.IstekId, "AylikGiderSablon", digest, template.Id);
        db.SaveChanges();
        return Results.Ok(Template(db, revision));
    });

    /// <summary>Şablon silme (docs/specs/2026-11-30-aylik-gider-sablonu-silme.md): yanlış girilen şablon gerekçeyle silinir; sürümleri
    /// ve iptal edilmiş ödeme kayıtları onunla kalkar, planlanan aylık satırları (türetilmiş) her ayda kaybolur. Kaydedilmiş (iptal
    /// edilmemiş) ödemesi olan şablon silinmez: o ödeme bir gider ve kasa hareketidir, önce iptal edilir. Denetim bağlamı silinen her
    /// satırı gerekçeyle yazar. Kilitli aya düşen sürüm ya da ödeme kaydı ay kilidinde (AyKilidiKurallari) reddedilir. Şablona
    /// bağlı bildirim yoktur (bildirimler kart, kredi, çek ve kasa eşiği içindir).</summary>
    private static IResult SablonSil(KasaDbContext db, int id, AylikGiderSablonSilYaz dto) => Run(db, () =>
    {
        Need(!string.IsNullOrWhiteSpace(dto.Aciklama) && dto.Aciklama.Length <= 2000, "Silme nedenini yazın.");
        KontrolKarakteri(dto.Aciklama, "Silme gerekçesi");
        using var denetim = db.Denetle(dto.Aciklama.Trim(), dto.IstekId);
        var digest = FinansHesaplari.Ozet(new { id, dto.Aciklama });
        if (FinansHesaplari.Tekrar(db, dto.IstekId, "AylikGiderSablonSil", digest, _ => Results.NoContent()) is { } replay)
            return replay;
        var template = db.AylikGiderSablonlar.SingleOrDefault(s => s.Id == id);
        Need(template is not null, "Şablon bulunamadı.", 404);
        Need(template.Surum == dto.Surum, "Kayıt değişmiş. Yenileyip tekrar deneyin.", 409);
        var payments = db.AylikGiderOdemeler.Where(p => p.SablonId == id).ToList();
        var paid = payments.Where(p => !p.Iptal).Select(p => p.Ay).Order().ToList();
        Need(paid.Count == 0, $"Bu şablonun kaydedilmiş ödemeleri var: {string.Join(", ", paid.Select(a => a.ToString("MM.yyyy", CultureInfo.InvariantCulture)))}. "
            + "Şablonu silmeden önce bu ödemeleri \"Ödemeyi iptal et\" ile iptal edin.", 409);
        db.AylikGiderOdemeler.RemoveRange(payments);
        db.AylikGiderRevizyonlar.RemoveRange(db.AylikGiderRevizyonlar.Where(r => r.SablonId == id).ToList());
        db.AylikGiderSablonlar.Remove(template);
        FinansHesaplari.IstekKaydet(db, dto.IstekId, "AylikGiderSablonSil", digest, id);
        db.SaveChanges();
        return Results.NoContent();
    });
    /// <summary>Benzer kayıt protokolü (gap-coklu-giris-cift-sayim-mutabakat-8): bankadan işlenmiş kira, elle gider, alış ödemesi,
    /// kart ödemesi ya da kredi taksidi olarak girilmiş aynı para. Kural benzerlik ucunun 'AylikGider' sorgusudur (aynı tutar,
    /// ±3 gün); kanal kümesi şablonun dağılımıdır, genel kasa şablonu kanal ayırmaz. İstemcinin kanalsız 'AylikGider' ön
    /// sorgusu bu denetimin üst kümesidir. Denetim yazmayla aynı transaction'da çalışır: ön sorgu ile kayıt arasında girilen
    /// kayıt da yakalanır. Benzer kayıt yoksa ya da BenzerOnay alanını göndermeyen istemci aynı isteği uyarıdan sonra
    /// değiştirmeden yeniden gönderdiyse null.</summary>
    private static IResult? Benzerler(KasaDbContext db, AylikGiderOdemeYaz dto, string digest, AylikGiderRevizyonEntity revision, IReadOnlyList<TakipKanalPayi> shares,
        BenzerUyarilari uyarilar, DateTimeOffset now)
    {
        var channels = shares.Where(s => s.KanalId is not null).Select(s => s.KanalId!.Value).ToHashSet();
        var records = new BenzerKayitServisi(db).Bul(new BenzerAramasi(BenzerAramaTurleri.AylikGider, dto.Tarih, revision.Tutar, Kanallar: channels.Count == 0 ? null : channels));
        if (records.Count == 0)
            return null;
        var names = BenzerKayitServisi.Liste(records.Select(k => BenzerKayitServisi.Satir(k)).ToList());
        var confirm = "; ayrı bir ödemeyse onaylayarak kaydedin.";
        if (dto.BenzerOnay is null)
        {
            if (uyarilar.Goruldu(dto.IstekId, digest, records, now))
                return null;
            uyarilar.Kaydet(dto.IstekId, digest, records, now);
            confirm = ". Ayrı bir ödemeyse bilgileri değiştirmeden ödemeyi yeniden kaydedin.";
        }
        return Results.Json(new { hata = $"Aynı tutarda yakın tarihli kayıt var: {names}. Aynı parayı ikinci kez girmediğinizi kontrol edin{confirm}", benzerler = records }, statusCode: 409);
    }

    /// <summary>
    /// BenzerOnay alanını göndermeyen istemciye (bugünkü web ve MAUI) verilen benzer kayıt uyarıları. İki istemci de 409'un
    /// 'hata' iletisini ödeme formunda gösterir, formu açık tutar ve değişmeyen gövdeye aynı istek kimliğini verir (web
    /// requestIdentity, MAUI TekrarAnahtari). Kullanıcı uyarıyı görüp aynı ödemeyi yeniden kaydederse ikinci istek onaydır.
    /// Onay yalnız aynı istek kimliği ve içerik özeti için, uyarıda gösterilen kayıtlarla sınırlı ve <see cref="Sure"/> boyunca
    /// geçerlidir: uyarıdan sonra girilen benzer kayıt ya da değişen içerik yeniden uyarılır. Defter süreç belleğindedir ve
    /// yazma transaction'ına girmez (409 hiçbir şey yazmaz); süreç yeniden başlarsa uyarı yeniden verilir (güvenli yön).
    /// </summary>
    internal sealed class BenzerUyarilari
    {
        public static readonly TimeSpan Sure = TimeSpan.FromMinutes(30);
        /// <summary>Bellek sınırı: dolduğunda süresi geçenler, gerekirse en eski uyarılar silinir.</summary>
        public const int EnFazla = 1000;
        private readonly ConcurrentDictionary<Guid, (string Ozet, HashSet<string> Kayitlar, DateTimeOffset Zaman)> _uyarilar = new();

        public bool Goruldu(Guid istek, string ozet, IEnumerable<BenzerKayitDto> kayitlar, DateTimeOffset simdi) =>
            _uyarilar.TryGetValue(istek, out var u) && u.Ozet == ozet && Gecerli(u.Zaman, simdi) && kayitlar.All(k => u.Kayitlar.Contains(Anahtar(k)));

        public void Kaydet(Guid istek, string ozet, IEnumerable<BenzerKayitDto> kayitlar, DateTimeOffset simdi)
        {
            if (_uyarilar.Count >= EnFazla)
            {
                foreach (var eski in _uyarilar.Where(x => !Gecerli(x.Value.Zaman, simdi)).Select(x => x.Key).ToList())
                    _uyarilar.TryRemove(eski, out _);
                foreach (var eski in _uyarilar.OrderBy(x => x.Value.Zaman).Take(_uyarilar.Count - EnFazla + 1).Select(x => x.Key).ToList())
                    _uyarilar.TryRemove(eski, out _);
            }
            _uyarilar[istek] = (ozet, kayitlar.Select(Anahtar).ToHashSet(StringComparer.Ordinal), simdi);
        }

        private static bool Gecerli(DateTimeOffset zaman, DateTimeOffset simdi) => simdi >= zaman && simdi - zaman <= Sure;
        private static string Anahtar(BenzerKayitDto k) => $"{k.Kaynak}#{k.Id}";
    }
    /// <summary>Ayın şablon başına satırları (<c>GET /api/aylik-giderler</c> yanıtının Kayitlar'ı): ayda geçerli sürümden aktif şablonun planı
    /// ya da ödenmiş (iptal edilmemiş) satırı, pasif şablonun yalnız ödenmiş satırı; planlanan tarih ve ada göre sıralı. Haftanın ayrıntısının
    /// ödenecek aylık giderleri de buradan okunur (<see cref="Servisler.HaftaAyrintisiServisi"/>).</summary>
    internal static IReadOnlyList<AylikGiderSatirDto> AySatirlari(KasaDbContext db, int yil, int ay)
    {
        var month = Month(yil, ay);
        var revisions = Revisions(db, month);
        var payments = db.AylikGiderOdemeler.AsNoTracking().Where(p => p.Ay == month && !p.Iptal).ToDictionary(p => p.SablonId);
        return revisions.Where(r => r.Aktif || payments.ContainsKey(r.SablonId))
            .Select(r => payments.TryGetValue(r.SablonId, out var paid) ? Paid(db, paid) : Row(db, r, month)).OrderBy(r => r.PlanlananTarih).ThenBy(r => r.Ad).ToList();
    }
    /// <summary><see cref="AySatirlari"/>'nın okuyamayacağı veri sorunları (yalnız onun okuduğu kayıtlarda): gider tanımı (revizyonu)
    /// bulunamayan ödeme, aynı şablonun ayda ikinci ödemesi, dağılımı okunamayan (bozuk ya da boş öğeli) gider tanımı. Boş liste: ayın
    /// kayıtları okunabiliyor. Haftanın ayrıntısı ayı okumadan önce sorar: bozuk ay ödeneceklerden atlanır, uç düşmez.</summary>
    internal static IReadOnlyList<string> AySatirlariSorunlari(KasaDbContext db, int yil, int ay)
    {
        var month = Month(yil, ay);
        var revisions = Revisions(db, month);
        var templates = revisions.Select(r => r.SablonId).ToHashSet();
        var monthPayments = db.AylikGiderOdemeler.AsNoTracking().Where(p => p.Ay == month && !p.Iptal).OrderBy(p => p.Id).ToList();
        var payments = monthPayments.Where(p => templates.Contains(p.SablonId)).ToList();
        var paidIds = payments.Select(p => p.RevizyonId).Distinct().ToArray();
        var paidRevisions = db.AylikGiderRevizyonlar.AsNoTracking().Where(r => paidIds.Contains(r.Id)).ToList();
        var sorunlar = new List<string>();
        void Ekle(string sorun, IEnumerable<int> idler)
        {
            var liste = idler.Distinct().Select(id => "#" + id.ToString(CultureInfo.InvariantCulture)).ToList();
            if (liste.Count > 0)
                sorunlar.Add(sorun + ": " + string.Join(", ", liste));
        }
        Ekle("gider tanımı bulunamayan ödeme", payments.Where(p => paidRevisions.All(r => r.Id != p.RevizyonId)).Select(p => p.Id));
        Ekle("aynı şablonun ikinci ödemesi", monthPayments.GroupBy(p => p.SablonId).SelectMany(g => g.Skip(1)).Select(p => p.Id));
        var read = revisions.Where(r => r.Aktif && payments.All(p => p.SablonId != r.SablonId)).Concat(paidRevisions);
        Ekle("dağılımı okunamayan gider tanımı (revizyon)", read.Where(r => VeriKarantinasi.Oku<KanalPayYaz>(r.DagilimJson) is null).Select(r => r.Id));
        return sorunlar;
    }
    private static List<AylikGiderRevizyonEntity> Revisions(KasaDbContext db, DateOnly month) => db.AylikGiderRevizyonlar.AsNoTracking().Where(r => r.GecerliAy <= month).ToList()
        .GroupBy(r => r.SablonId).Select(g => g.OrderByDescending(r => r.GecerliAy).ThenByDescending(r => r.Surum).First()).ToList();
    private static AylikGiderSablonDto Template(KasaDbContext db, AylikGiderRevizyonEntity r) => new(r.SablonId, r.Surum, r.Ad, r.Tur, r.Tutar, r.OdemeGunu, r.DagilimTuru,
        FinansTakipServisi.Adlandir(db, FinansTakipServisi.Read<KanalPayYaz>(r.DagilimJson)), r.GecerliAy, r.Aktif);
    private static AylikGiderSatirDto Row(KasaDbContext db, AylikGiderRevizyonEntity r, DateOnly month) => new(r.SablonId, r.Surum, r.Ad, r.Tur, r.Tutar,
        FinansTakipServisi.Gun(month, r.OdemeGunu), r.DagilimTuru, FinansTakipServisi.Adlandir(db, FinansTakipServisi.Read<KanalPayYaz>(r.DagilimJson)), AylikGiderDurumlari.Planlandi);
    private static AylikGiderSatirDto Paid(KasaDbContext db, AylikGiderOdemeEntity p, IReadOnlyDictionary<int, DateTimeOffset>? cancelTimes = null) =>
        Row(db, db.AylikGiderRevizyonlar.AsNoTracking().Single(r => r.Id == p.RevizyonId), p.Ay) with
        {
            Durum = p.Iptal ? AylikGiderDurumlari.Iptal : AylikGiderDurumlari.Odendi,
            OdemeId = p.Id,
            OdemeTarihi = p.Tarih,
            IslemId = p.IslemId,
            IptalAciklamasi = p.Iptal ? p.IptalAciklamasi : null,
            IptalZamani = !p.Iptal ? null : cancelTimes is null ? DenetimOkuma.IptalAni<AylikGiderOdemeEntity>(db, p.Id) : cancelTimes.TryGetValue(p.Id, out var an) ? an : null,
        };
    /// <summary>Ödeme ya da iptal isteğinin tekrarı: ödemenin bugünkü satırı. Şablon silindiyse (iptal edilmiş ödeme kaydı onunla
    /// kalkar) sunucu hatası yerine okunur 404.</summary>
    private static IResult OdemeTekrari(KasaDbContext db, int odemeId) =>
        db.AylikGiderOdemeler.SingleOrDefault(p => p.Id == odemeId) is { } odeme ? Results.Ok(Paid(db, odeme)) : SablonSilinmis();
    /// <summary>Silinmiş şablonun (<see cref="SablonSil"/>) eski kayıt, ödeme ya da iptal isteği tekrarlandığında.</summary>
    private static IResult SablonSilinmis() => Results.Json(new { hata = "Şablon silinmiş." }, statusCode: 404);
    internal static DateOnly Month(int year, int month) { Need(year is >= 1 and <= 9990 && month is >= 1 and <= 12, "Geçerli ay seçin."); return new(year, month, 1); }
    /// <summary>Şablonun türünden (Kira/Maas/Fatura/Diger) yeni ödemenin gider türü; göçün geri dolum SQL'iyle aynı eşleme.</summary>
    internal static string? SablonGiderTuru(string tur) => tur switch
    {
        "Kira" => GiderTurleri.KiraAidat,
        "Maas" => GiderTurleri.Maas,
        "Fatura" => GiderTurleri.Fatura,
        "Diger" => GiderTurleri.Diger,
        _ => null,
    };
    internal static void Text(string? value) => Need(!string.IsNullOrWhiteSpace(value) && value.Length <= 2000, "Ad/açıklama zorunlu ve en fazla 2000 karakter olmalı.");
    /// <summary>GirdiDogrulama.Metin'den geçmeyen serbest metne aynı kontrol karakteri kuralı (XLSX dışa aktarımı, ekranlar).</summary>
    internal static void KontrolKarakteri(string? value, string label)
    {
        var message = GirdiDogrulama.GecersizKarakterIletisi(value);
        Need(message is null, $"{label}: {message}");
    }
    internal static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool test, string message, int status = 400) { if (!test) throw new AylikGiderHatasi(message, status); }
    /// <summary>Okuma ucu: tutarlı, yazmaya kapalı anlık görüntüde (<see cref="OkumaAnlikGoruntusu"/>) çalışır; yazma kilidi
    /// almaz. Doğrulama hataları yazma yolundakiyle aynı biçimde döner.</summary>
    internal static IResult Oku(KasaDbContext db, Func<IResult> action) => AlisEndpoints.Oku(db, () =>
    {
        try
        { return action(); }
        catch (AylikGiderHatasi e) { return Results.Json(new { hata = e.Message }, statusCode: e.Status); }
    });
    internal static IResult Run(KasaDbContext db, Func<IResult> action)
    {
        try
        { return AlisEndpoints.Mutate(db, action); }
        catch (AylikGiderHatasi e) { return Results.Json(new { hata = e.Message }, statusCode: e.Status); }
        finally { db.AylikGiderDegisikligi = false; }
    }
    private sealed class AylikGiderHatasi(string message, int status) : Exception(message) { public int Status => status; }
}
