using System.Text.Json;
using System.Text.Json.Nodes;
using Kasa.Api.Data;
using Kasa.Api.Denetim;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;
using static Kasa.Api.FinansTakipServisi;

namespace Kasa.Api;

public static partial class FinansTakipEndpoints
{
    public static WebApplication MapFinansTakipEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/takip").RequireAuthorization("Finans");
        MapKartMasrafEndpoints(api);
        // Okumalar salt okunur anlık görüntüde, istek başına tek hesap bağlamıyla (kart verisi bir kez okunur); Sync yapmaz.
        api.MapGet("/kartlar", (KasaDbContext db, CancellationToken ct) => View(db, b => db.KrediKartlari.Select(k => k.Id).ToList().Select(id => Kart(b, id)).ToList(), ct));
        api.MapGet("/kartlar/{id:int}", (int id, KasaDbContext db, CancellationToken ct) => View(db, b => { Require(db.KrediKartlari.Any(k => k.Id == id), "Kart bulunamadı.", 404); return Kart(b, id); }, ct));
        api.MapGet("/krediler", (KasaDbContext db, CancellationToken ct) => View(db, b => db.Krediler.Select(k => k.Id).ToList().Select(id => Kredi(b, id)).ToList(), ct));
        api.MapGet("/krediler/{id:int}", (int id, KasaDbContext db, CancellationToken ct) => View(db, b => { Require(db.Krediler.Any(k => k.Id == id), "Kredi bulunamadı.", 404); return Kredi(b, id); }, ct));
        api.MapGet("/ozet", (int? gun, KasaDbContext db, CancellationToken ct) => View(db, b => Ozet(b, gun ?? 30), ct));

        api.MapPost("/kartlar", (KartTakipYaz dto, KasaDbContext db) => Change(db, true, 0, null, dto.IstekId, "KartYeni", dto, () =>
        {
            ValidateCard(dto, db, true);
            var card = new KrediKartiEntity
            {
                Ad = dto.Ad.Trim(),
                Limit = dto.Limit,
                Borc = dto.AcilisBorc,
                KesimTarihi = new(2000, 1, dto.KesimGunu),
                SonOdemeTarihi = new(2000, 1, dto.SonOdemeGunu)
            };
            db.KrediKartlari.Add(card);
            db.SaveChanges();
            db.TakipKartlar.Add(new() { KrediKartiId = card.Id, Baslangic = dto.AcilisTarihi });
            db.SaveChanges();
            if (dto.AcilisBorc != 0)
                HarcamaEkle(db, card, new() { KrediKartiId = card.Id, Tarih = dto.AcilisTarihi, Aciklama = AcilisBorcuAciklamasi, Tutar = dto.AcilisBorc, DagilimJson = Json(dto.AcilisDagilimlari) });
            return card.Id;
        })).RequireAuthorization("Editor");
        api.MapPut("/kartlar/{id:int}", (int id, KartTakipYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartDuzelt", dto, () =>
        {
            ManagedCard(db, id);
            ValidateCard(dto, db, false);
            var card = db.KrediKartlari.Single(k => k.Id == id);
            card.Ad = dto.Ad.Trim();
            card.Limit = dto.Limit;
            card.KesimTarihi = new(2000, 1, dto.KesimGunu);
            card.SonOdemeTarihi = new(2000, 1, dto.SonOdemeGunu);
            return id;
        })).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/durum", (int id, TakipDurumYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartDurum", dto, () =>
        { Text(dto.Aciklama); ManagedCard(db, id).Aktif = dto.Aktif; return id; }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/harcamalar", (int id, KartHarcamaYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartHarcama", dto, () =>
        {
            ApplyCardCharge(db, id, dto);
            return id;
        })).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/harcamalar/{harcamaId:int}/iptal", (int id, int harcamaId, TakipIptalYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartHarcamaIptal", new { harcamaId, dto }, () =>
        {
            CancelCardCharge(db, id, harcamaId, dto.Aciklama);
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPut("/kartlar/{id:int}/ekstreler/{ekstreId:int}", (int id, int ekstreId, KartEkstreYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartEkstre", new { ekstreId, dto }, () =>
        {
            ManagedCard(db, id);
            Date(dto.SonOdemeTarihi);
            Text(dto.Aciklama);
            var s = db.TakipEkstreler.SingleOrDefault(s => s.Id == ekstreId && s.KrediKartiId == id);
            Require(s is not null, "Ekstre bulunamadı.", 404);
            Require(dto.SonOdemeTarihi >= s!.KesimTarihi, "Son ödeme kesimden önce olamaz.");
            if (dto.AsgariOdeme is { } min)
                Money(min);
            s.SonOdemeTarihi = dto.SonOdemeTarihi;
            s.AsgariOdeme = dto.AsgariOdeme;
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/odeme-onizleme", (int id, KartTakipOdemeYaz dto, KasaDbContext db) => View(db, () =>
        { ValidatePayment(db, id, dto); return OdemeEtkisi(db, id, OdemePaylari(db, id, dto.Tutar, dto.EkstreId)); })).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/odemeler", (int id, KartTakipOdemeYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartOdeme", dto, () =>
        {
            ValidatePayment(db, id, dto);
            db.TakipKartOdemeler.Add(new() { KrediKartiId = id, Tarih = dto.Tarih, Tutar = dto.Tutar, Not = dto.Not?.Trim(), PaylarJson = Json(OdemePaylari(db, id, dto.Tutar, dto.EkstreId)) });
            return id;
        })).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/odemeler/{odemeId:int}/iptal", (int id, int odemeId, TakipIptalYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartOdemeIptal", new { odemeId, dto }, () =>
        {
            CancelCardPayment(db, id, odemeId, dto.Aciklama);
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapGet("/kartlar/{id:int}/devir", (int id, KasaDbContext db) => View(db, () => Devir(db, id)));
        api.MapPost("/kartlar/{id:int}/devir-duzelt", (int id, KartDevirDuzeltYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartDevirDuzelt", dto, () =>
        {
            DevirDuzelt(db, id, dto);
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/gecis-onizleme", (int id, KartGecisYaz dto, KasaDbContext db) => View(db, () => CardPreview(db, id, dto))).RequireAuthorization("Editor");
        api.MapPost("/kartlar/{id:int}/gecis", (int id, KartGecisYaz dto, KasaDbContext db) => Change(db, true, id, dto.Surum, dto.IstekId, "KartGecis", dto, () =>
        {
            var preview = CardPreview(db, id, dto);
            Require(dto.Onay, "Geçiş önizlemesi onaylanmalı.");
            Require(preview.GenelKasaAnlikFarki <= 0, $"Kasada önceden sayılan tutar önerilen tutarı ({Tl(preview.OnerilenKasadaSayilanTutar!.Value)}) aşamaz: aşan {Tl(preview.GenelKasaAnlikFarki)} kasadan hiçbir zaman düşmez. Bankadaki kalan borcu ve eski kart kayıtlarını doğrulayıp yeniden önizleyin.", 409);
            Require(preview.KabulEdilebilir, $"Kasada önceden sayılan tutar en az {Tl(preview.EnAzKasadaSayilanTutar!.Value)} olmalı: altındaki kısım eski kuralla düşmüş/düşecek borçtur ve ödendiğinde kasadan ikinci kez düşer. Yalnız açılış borcu kasadan ayrıca ödenebilir; tutarı doğrulayıp yeniden önizleyin.", 409);
            KartGecisiYaz(db, id, dto.Baslangic, dto.KalanBorc, dto.KasadaOncedenSayilanTutar, dto.Dagilimlar, dto.Aciklama);
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapDelete("/kartlar/{id:int}", (int id, [Microsoft.AspNetCore.Mvc.FromBody] KartSilYaz dto, KasaDbContext db) => KartSil(db, id, dto))
            .RequireAuthorization("Editor");

        MapLoans(api);
        MapCekEndpoints(api);
        return app;
    }

    /// <summary>Kart ve PDF kaynaklı ödeme iptalinde aynı avans tahsislerini birlikte kapatır.</summary>
    internal static void CancelCardPayment(KasaDbContext db, int cardId, int paymentId, string? reason)
    {
        ManagedCard(db, cardId);
        Text(reason);
        var payment = db.TakipKartOdemeler.SingleOrDefault(p => p.Id == paymentId && p.KrediKartiId == cardId);
        Require(payment is not null, "Ödeme bulunamadı.", 404);
        Require(!db.TakipAvansTahsisleri.Any(t => t.OdemeId == paymentId), "Kilitli avans dağıtımı ayrıca iptal edilemez; gerekirse avansı yatıran ödemeyi (dönemi açıksa) iptal edin.", 409);
        payment!.Iptal = true;
        // Kaynak avans iptal edilince dağıtımları da iptal olur; yoksa kanal payları sahipsiz kalır.
        var allocations = db.TakipAvansTahsisleri.Where(t => t.KaynakOdemeId == paymentId).Select(t => t.OdemeId).ToList();
        foreach (var allocation in db.TakipKartOdemeler.Where(p => allocations.Contains(p.Id) && !p.Iptal).ToList())
            allocation.Iptal = true;
    }

    internal static void ApplyCardCharge(KasaDbContext db, int id, KartHarcamaYaz dto)
    {
        var track = ManagedCard(db, id);
        Require(track.Aktif, "Kart yeni kullanıma kapalı.", 409);
        Money(dto.Tutar, true);
        Require(dto.Tutar != 0, "Harcama sıfır olamaz.");
        Text(dto.Aciklama);
        Date(dto.Tarih);
        Require(dto.Aciklama.Trim() != KartGecisHesabi.DevirAciklamasi, "Bu açıklama eski borç devrine ayrılmıştır; harcamayı başka bir açıklamayla girin.");
        Require(dto.Tarih >= track.Baslangic, "Harcama takip başlangıcından önce olamaz.");
        Require(dto.TaksitSayisi is >= 1 and <= 60 && (dto.Tutar > 0 || dto.TaksitSayisi == 1), "Taksit sayısı 1–60; iade tek taksit olmalı.");
        Require(dto.Tarih.Year <= 9990, "Taksit planı tarih sınırını aşıyor.");
        if (dto.IlkKesimTarihi is { } cut)
        { Date(cut); Require(cut >= dto.Tarih && cut.Year <= 9990, "İlk kesim harcamadan önce olamaz."); }
        ValidateShares(db, dto.Dagilimlar, Math.Abs(dto.Tutar));
        IReadOnlyList<KanalPayYaz> shares = dto.Dagilimlar;
        TakipIadeHesabiEntity? iadeHesabi = null;
        if (dto.Tutar < 0)
        {
            var source = db.TakipHarcamalar.SingleOrDefault(h => h.Id == dto.KaynakHarcamaId && h.KrediKartiId == id && !h.Iptal && h.Tutar > 0);
            Require(source is not null, "İade için bu karta ait pozitif kaynak harcamayı seçin.");
            var refunded = -db.TakipHarcamalar.Where(h => h.KaynakHarcamaId == source.Id && !h.Iptal).ToList().Sum(h => h.Tutar);
            Require(-dto.Tutar + refunded <= source.Tutar, "Toplam iade kaynak harcamayı aşamaz.");
            var taxIds = db.TakipKartTaksitler.Where(t => t.HarcamaId == source.Id).Select(t => t.Id).ToArray();
            var outstanding = KalanTaksitler(db, id);
            Require(-dto.Tutar <= taxIds.Sum(t => outstanding.GetValueOrDefault(t)), "Ödenmiş harcama iadesi bu akışta desteklenmiyor; mevcut ödeme kayıtları değişmedi.", 409);
            var refunds = db.TakipHarcamalar.Where(h => h.KaynakHarcamaId == source.Id && !h.Iptal).ToList();
            var accounts = IadeHesaplariOku(db.TakipIadeHesaplari, refunds);
            var sourceShares = IadeHesabi(KaynakPaylari(db, source), refunds, accounts).Kalan;
            Require(sourceShares.Count > 0, "İade öncesi kaynak harcamanın kanal dağılımını belirleyin.", 409);
            var paidTotal = db.TakipKartOdemeler.Where(p => p.KrediKartiId == id && !p.Iptal).AsEnumerable()
                .SelectMany(p => Read<KartTaksitPayi>(p.PaylarJson)).Where(p => taxIds.Contains(p.TaksitId)).Sum(p => p.Tutar);
            // Pay okumalarla aynı kuralla (IadePayi) hesaplanır ve iade anındaki ödenmiş tutar saklanır: kaynak alış sonradan
            // yeniden dağıtılsa da iade payı kaynağın güncel oranını izler (gap-coklu-giris-cift-sayim-mutabakat-3).
            shares = IadePayi(sourceShares, paidTotal, -dto.Tutar, out var overflow);
            Require(overflow == 0, "İade kaynak harcamanın ödenmemiş kanal paylarını aşıyor; mevcut ödeme kayıtları değişmedi.", 409);
            var counted = EtkinKasadaSayilan(source, refunds, accounts);
            var refundShares = shares.ToDictionary(p => p.KanalId, p => p.Tutar);
            var proposed = sourceShares.Select(p => new KanalPayYaz(p.KanalId, p.Tutar - refundShares.GetValueOrDefault(p.KanalId))).Where(p => p.Tutar > 0).ToList();
            // D'Hondt ağırlıkları değişince eski ödemelerin tek kuruşu bile
            // başka kanala taşınabilir. Bu akış geçmiş payları değiştiremez.
            bool SameAt(decimal total) => Oranla(sourceShares, total).OrderBy(p => p.KanalId).SequenceEqual(Oranla(proposed, total).OrderBy(p => p.KanalId));
            decimal prior = 0;
            foreach (var previous in db.TakipKartOdemeler.Where(p => p.KrediKartiId == id && !p.Iptal).OrderBy(p => p.Id).ToList())
            {
                var paidAmount = Read<KartTaksitPayi>(previous.PaylarJson).Where(p => taxIds.Contains(p.TaksitId)).Sum(p => p.Tutar);
                if (paidAmount == 0)
                    continue;
                Require(SameAt(prior + paidAmount) && SameAt(Math.Max(0, prior - counted))
                    && SameAt(Math.Max(0, prior + paidAmount - counted)),
                    "Bu iade önceki ödemenin kanal paylarını değiştireceği için uygulanamadı; mevcut ödeme kayıtları değişmedi.", 409);
                prior += paidAmount;
            }
            Require(dto.Dagilimlar.Count == 0 || dto.Dagilimlar.OrderBy(p => p.KanalId).SequenceEqual(shares.OrderBy(p => p.KanalId)), "İade payları kaynak harcamanın oranıyla aynı olmalı; boş bırakırsanız kaynaktan hesaplanır.");
            // finance-2: eski borç devrinin henüz ödenmemiş, kasada önceden sayılmış kısmı iade edilirse o kısım eski
            // kuralla kasadan düşülmüş ama bankaya hiç ödenmeyecektir: iade tarihinde kasaya geri döner ve devrin sonraki
            // ödemelerinde kasada sayılmış kabul edilmez. Önceki ödemelerin kasa etkisi değişmez (düzeltme ödenmemiş
            // sayılmış kısmı aşmaz).
            var correction = counted > 0 ? Math.Min(-dto.Tutar, Math.Max(0, counted - paidTotal)) : 0;
            iadeHesabi = new() { IadeAnindaOdenen = paidTotal, KasadaSayilanDuzeltme = correction };
        }
        else
            Require(dto.KaynakHarcamaId is null, "Kaynak harcama yalnız iadede seçilir.");
        var charge = new TakipHarcamaEntity { KrediKartiId = id, Tarih = dto.Tarih, Aciklama = dto.Aciklama.Trim(), Tutar = dto.Tutar, TaksitSayisi = dto.TaksitSayisi, DagilimJson = Json(shares), KaynakHarcamaId = dto.KaynakHarcamaId };
        HarcamaEkle(db, db.KrediKartlari.Single(c => c.Id == id), charge, dto.IlkKesimTarihi);
        if (iadeHesabi is not null)
        { iadeHesabi.HarcamaId = charge.Id; db.TakipIadeHesaplari.Add(iadeHesabi); db.SaveChanges(); }
    }
    internal static void CancelCardCharge(KasaDbContext db, int id, int harcamaId, string aciklama)
    {
        ManagedCard(db, id);
        Text(aciklama);
        var charge = db.TakipHarcamalar.SingleOrDefault(h => h.Id == harcamaId && h.KrediKartiId == id);
        Require(charge is not null, "Harcama bulunamadı.", 404);
        // Giderden gelen harcama kaynağından düzeltilir (gap-coklu-giris-cift-sayim-mutabakat-5): alış ödemesi alıştan ayrılır (ödenmemiş
        // harcama iptal olur, ekstreden gelen ekstre kaydına döner), ödenmemiş genel gider silinir; ödenmişse açıklamalı iade girilir.
        if (charge!.IslemId is { } islem)
            Require(false, db.AlisOdemeler.Where(o => o.IslemId == islem).Select(o => (int?)o.AlisId).FirstOrDefault() is { } alis
                ? $"Bu kart harcaması Alış #{alis} ödemesine bağlı; önce alış ödemesini alıştan ayırın."
                : $"Bu kart harcaması Gider #{islem} kaydından geliyor; harcama ödenmediyse gideri İşlemler ekranından silin, ödendiyse açıklamalı iade girin.", 409);
        // finance-2: iptal, eski kuralla kasadan düşülmüş devrin kasada önceden sayılan tutarını kaybettirirdi.
        Require(charge.KasadaOncedenSayilanTutar <= 0, "Eski borç devri iptal edilemez; kalan borcu veya kasada önceden sayılan tutarı 'Devri düzelt' ile değiştirin.", 409);
        Require(!db.TakipHarcamalar.Any(h => h.KaynakHarcamaId == charge.Id && !h.Iptal), "İadesi bulunan harcama iptal edilemez.", 409);
        if (charge.KaynakHarcamaId is { } refundSource)
        {
            var sourceTaxes = db.TakipKartTaksitler.Where(t => t.HarcamaId == refundSource).Select(t => t.Id).ToHashSet();
            Require(!db.TakipKartOdemeler.Where(p => p.KrediKartiId == id && !p.Iptal).AsEnumerable().Any(p => Read<KartTaksitPayi>(p.PaylarJson).Any(x => sourceTaxes.Contains(x.TaksitId))),
                "Ödemesi bulunan kaynağın iadesi bu akışta iptal edilemez; önceki ödeme payları korunur.", 409);
        }
        var ids = db.TakipKartTaksitler.Where(t => t.HarcamaId == harcamaId).Select(t => t.Id).ToHashSet();
        Require(!db.TakipKartOdemeler.Where(p => p.KrediKartiId == id && !p.Iptal).AsEnumerable().Any(p => Read<KartTaksitPayi>(p.PaylarJson).Any(x => ids.Contains(x.TaksitId))), "Ödeme bağlı harcama iptal edilemez; iade girin.", 409);
        charge.Iptal = true;
    }
    /// <summary>Geçişli kartın eski borç devri ve düzeltme sınırları (finance-2).</summary>
    internal static KartDevirDto Devir(KasaDbContext db, int id)
    {
        Require(db.KrediKartlari.Any(k => k.Id == id), "Kart bulunamadı.", 404);
        var track = db.TakipKartlar.AsNoTracking().SingleOrDefault(t => t.KrediKartiId == id);
        Require(track is { EskiKayit: true }, "Bu kart eski karttan geçişle takibe alınmadı; eski borç devri yok.", 404);
        var devir = KartGecisHesabi.AktifDevir(db.TakipHarcamalar.AsNoTracking(), track);
        var oneri = KartGecisHesabi.DevirOnerisi(db, track, devir?.Tutar ?? 0);
        decimal geriDonen = 0;
        if (devir is not null)
        {
            var iadeler = db.TakipHarcamalar.AsNoTracking().Where(h => h.KaynakHarcamaId == devir.Id && !h.Iptal).ToList();
            geriDonen = IadeHesaplariOku(db.TakipIadeHesaplari.AsNoTracking(), iadeler).Values.Sum(h => h.KasadaSayilanDuzeltme);
        }
        var engel = DevirEngeli(db, track, devir);
        return new(devir?.Id, track.Baslangic, devir?.Tutar ?? 0, devir?.KasadaOncedenSayilanTutar ?? 0, geriDonen,
            devir is null ? [] : Adlandir(db, Read<KanalPayYaz>(devir.DagilimJson)), track.EskiDusumKurali.ToString(),
            oneri.SistemKartBorcu, oneri.RaporDisiTutar, oneri.AcilisBorcu, oneri.Onerilen, oneri.EnAz, engel is null, engel);
    }
    /// <summary>Devir düzeltmesinin engeli: kilitli dönem (K4), devre yapılmış ödeme (önceki ödemelerin kasa etkisi değişirdi)
    /// ya da etkin iade (kasaya geri dönen tutar devre bağlı). Engel yoksa null.</summary>
    private static string? DevirEngeli(KasaDbContext db, TakipKartEntity track, TakipHarcamaEntity? devir)
    {
        if (db.AyKilidi.AsNoTracking().Select(k => k.KilitliSonTarih).Single() is { } son && track.Baslangic <= son)
            return $"Devir tarihi ({KartGecisHesabi.Tarih(track.Baslangic)}) kilitli dönemde; düzeltme için ilgili ayı gerekçeyle açın.";
        if (devir is null)
            return null;
        var taxes = db.TakipKartTaksitler.Where(t => t.HarcamaId == devir.Id).Select(t => t.Id).ToHashSet();
        if (db.TakipKartOdemeler.AsNoTracking().Where(p => p.KrediKartiId == track.KrediKartiId && !p.Iptal).AsEnumerable()
            .Any(p => Read<KartTaksitPayi>(p.PaylarJson).Any(x => taxes.Contains(x.TaksitId))))
            return "Devre ödeme kaydedilmiş: düzeltme önceki ödemelerin kasa etkisini değiştirirdi. Banka borcu farkını iade ya da faiz / masraf olarak girin.";
        if (db.TakipHarcamalar.Any(h => h.KaynakHarcamaId == devir.Id && !h.Iptal))
            return "Devrin iadesi var: önce iadeyi gerekçeyle iptal edin (iadenin kasaya geri döndürdüğü tutar da kalkar).";
        return null;
    }
    /// <summary>Eski borç devrinin düzeltmesi (finance-2): etkin devir iptal edilir, aynı tarih ve açıklamayla yeni kalan
    /// borç, kasada önceden sayılan tutar ve kanal paylarıyla yazılır. Sınırlar geçiş onayındakiyle aynıdır
    /// (<see cref="KartGecisHesabi.DevirOnerisi"/>). Gerekçe, önceki ve yeni değerlerle Change üzerinden denetim izine
    /// yazılır; devir tarihi kilitli dönemdeyse reddedilir (K4).</summary>
    private static void DevirDuzelt(KasaDbContext db, int id, KartDevirDuzeltYaz dto)
    {
        var track = ManagedCard(db, id);
        Require(track.EskiKayit, "Bu kart eski karttan geçişle takibe alınmadı; devir düzeltmesi yalnız geçişli kartta yapılır.", 409);
        Money(dto.KalanBorc, true);
        Money(dto.KasadaOncedenSayilanTutar);
        Text(dto.Aciklama);
        ValidateShares(db, dto.Dagilimlar, Math.Abs(dto.KalanBorc));
        Require(dto.KasadaOncedenSayilanTutar <= Math.Max(0, dto.KalanBorc), "Önceden sayılan tutar kalan borcu aşamaz.");
        var devir = KartGecisHesabi.AktifDevir(db.TakipHarcamalar, track);
        Require(devir?.Id == dto.HarcamaId, "Eski borç devri değişmiş. Yenileyip tekrar deneyin.", 409);
        Require(devir is not null || dto.KalanBorc != 0, "Düzeltilecek devir yok; kalan borç girin.");
        if (DevirEngeli(db, track, devir) is { } engel)
            Require(false, engel, 409);
        var oneri = KartGecisHesabi.DevirOnerisi(db, track, dto.KalanBorc);
        Require(dto.KasadaOncedenSayilanTutar <= oneri.Onerilen, $"Kasada önceden sayılan tutar önerilen tutarı ({Tl(oneri.Onerilen)}) aşamaz: aşan kısım kasadan hiçbir zaman düşmez.", 409);
        Require(dto.KasadaOncedenSayilanTutar >= oneri.EnAz, $"Kasada önceden sayılan tutar en az {Tl(oneri.EnAz)} olmalı: altındaki kısım eski kuralla düşmüş/düşecek borçtur ve ödendiğinde kasadan ikinci kez düşer.", 409);
        if (devir is not null)
            devir.Iptal = true;
        if (dto.KalanBorc != 0)
            HarcamaEkle(db, db.KrediKartlari.Single(c => c.Id == id), new()
            {
                KrediKartiId = id,
                Tarih = track.Baslangic,
                Aciklama = KartGecisHesabi.DevirAciklamasi,
                Tutar = dto.KalanBorc,
                KasadaOncedenSayilanTutar = dto.KasadaOncedenSayilanTutar,
                DagilimJson = Json(dto.Dagilimlar)
            });
    }
    private static void MapLoans(RouteGroupBuilder api)
    {
        api.MapPost("/krediler", (KrediTakipYaz dto, KasaDbContext db) => Change(db, false, 0, null, dto.IstekId, "KrediYeni", dto, () =>
        {
            Text(dto.Ad);
            Money(dto.CekilenTutar);
            Money(dto.AylikOdeme);
            Date(dto.CekimTarihi);
            Date(dto.IlkTaksitTarihi);
            ValidateChannels(db, dto.KanalIdleri);
            Require(dto.TaksitSayisi is >= 1 and <= 600 && dto.IlkTaksitTarihi.Year < 9940, "Taksit sayısı/tarih aralığı geçersiz.");
            Require(dto.IlkTaksitTarihi > dto.CekimTarihi && dto.AylikOdeme > 0, "İlk taksit çekimden sonra, tutar pozitif olmalı.");
            Money(dto.AylikOdeme * dto.TaksitSayisi);
            var baseline = db.Ayarlar.Select(a => a.TakipBaslangic).First();
            Require(dto.MevcutKredi || dto.CekimTarihi >= baseline, "Yeni çekim takip başlangıcından önce olamaz.");
            if (dto.MevcutKredi)
                Require(dto.IlkTaksitTarihi >= Bugun, "Mevcut kredide yalnız kalan ileri taksit planını girin.");
            var loan = new KrediEntity
            {
                Ad = dto.Ad.Trim(),
                CekilenTutar = dto.CekilenTutar,
                CekimTarihi = dto.CekimTarihi,
                TaksitSayisi = dto.TaksitSayisi,
                AylikOdeme = dto.AylikOdeme,
                OdemeGunu = dto.IlkTaksitTarihi.Day,
                KanalId = dto.KanalIdleri.Count == 1 ? dto.KanalIdleri[0] : null,
                Kanal = dto.KanalIdleri.Count == 1 ? db.Kanallar.Single(k => k.Id == dto.KanalIdleri[0]).Ad : KanalEtiketleri.Ortak
            };
            db.Krediler.Add(loan);
            db.GecmisEtkisizKrediOlusturma = dto.MevcutKredi;
            try
            { db.SaveChanges(); }
            finally { db.GecmisEtkisizKrediOlusturma = false; }
            db.TakipKrediler.Add(new()
            {
                KrediId = loan.Id,
                Baslangic = dto.MevcutKredi ? Bugun : dto.CekimTarihi,
                MevcutKredi = dto.MevcutKredi,
                KanalIdleriJson = Json(dto.KanalIdleri.Order()),
                CekimPaylariJson = Json(EsitPaylar(dto.KanalIdleri, dto.CekilenTutar))
            });
            db.SaveChanges();
            decimal cumulative = 0;
            for (var i = 0; i < dto.TaksitSayisi; i++)
            {
                db.TakipKrediTaksitler.Add(new()
                {
                    KrediId = loan.Id,
                    No = i + 1,
                    Tarih = Gun(dto.IlkTaksitTarihi.AddMonths(i), dto.IlkTaksitTarihi.Day),
                    Tutar = dto.AylikOdeme,
                    DagilimJson = Json(EsitPaylar(dto.KanalIdleri, dto.AylikOdeme, cumulative))
                });
                cumulative += dto.AylikOdeme;
            }
            return loan.Id;
        })).RequireAuthorization("Editor");
        api.MapPost("/krediler/{id:int}/durum", (int id, TakipDurumYaz dto, KasaDbContext db) => Change(db, false, id, dto.Surum, dto.IstekId, "KrediDurum", dto, () =>
        { Text(dto.Aciklama); ManagedLoan(db, id).Aktif = dto.Aktif; return id; }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPut("/krediler/{id:int}/taksitler/{taksitId:int}", (int id, int taksitId, KrediTaksitYaz dto, KasaDbContext db) => Change(db, false, id, dto.Surum, dto.IstekId, "KrediTaksit", new { taksitId, dto }, () =>
        {
            var track = ManagedLoan(db, id);
            Text(dto.Aciklama);
            Text(dto.Not, false);
            Money(dto.Tutar);
            Date(dto.Tarih);
            var row = db.TakipKrediTaksitler.SingleOrDefault(t => t.Id == taksitId && t.KrediId == id);
            Require(row is not null, "Taksit bulunamadı.", 404);
            if (row!.Tarih <= Bugun)
                Require(row.Tarih == dto.Tarih && row.Tutar == dto.Tutar && row.Iptal == dto.Iptal, "Kasaya işlenmiş taksidin tutarı/tarihi değiştirilemez; yalnız not eklenebilir.", 409);
            else
                Require(dto.Tarih > Bugun && dto.Tarih >= track.Baslangic, "Plan değişikliği ileri bir tarih olmalı.");
            row.Tarih = dto.Tarih;
            row.Tutar = dto.Tutar;
            row.Iptal = dto.Iptal;
            row.Not = dto.Not?.Trim();
            if (row.Tarih > Bugun)
            {
                var rows = db.TakipKrediTaksitler.Where(t => t.KrediId == id).OrderBy(t => t.No).ToList();
                decimal previous = 0;
                foreach (var t in rows.Where(t => !t.Iptal))
                {
                    if (t.Tarih > Bugun)
                        t.DagilimJson = Json(EsitPaylar(Read<int>(track.KanalIdleriJson), t.Tutar, previous));
                    previous += t.Tutar;
                }
            }
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPost("/krediler/{id:int}/erken-kapat", (int id, KrediKapatYaz dto, KasaDbContext db) =>
        {
            string? kayit = null;
            return Change(db, false, id, dto.Surum, dto.IstekId, "KrediKapat", dto, () =>
            {
                var track = ManagedLoan(db, id);
                Text(dto.Aciklama);
                Money(dto.Tutar);
                Date(dto.Tarih);
                Require(dto.Tarih >= Bugun, "Kapama geçmişe yazılamaz.");
                var rows = db.TakipKrediTaksitler.Where(t => t.KrediId == id).ToList();
                Require(dto.Tarih != Bugun || !rows.Any(t => !t.Iptal && t.Tarih == Bugun), "Bugünkü taksit kasaya işlendi; kapama için yarın veya sonrası seçin.", 409);
                Require(rows.Any(t => !t.Iptal && t.Tarih >= dto.Tarih), "Kapatılacak ileri taksit yok.", 409);
                var iptaller = rows.Where(t => !t.Iptal && t.Tarih >= dto.Tarih).ToList();
                foreach (var row in iptaller)
                    row.Iptal = true;
                var kapama = new TakipKrediTaksitEntity { KrediId = id, No = rows.Max(t => t.No) + 1, Tarih = dto.Tarih, Tutar = dto.Tutar, Not = KrediNotlari.ErkenKapama + dto.Aciklama.Trim(), DagilimJson = Json(EsitPaylar(Read<int>(track.KanalIdleriJson), dto.Tutar)) };
                db.TakipKrediTaksitler.Add(kapama);
                db.SaveChanges();
                kayit = Json(new KrediKapamaKaydi(kapama.Id, iptaller.Select(t => t.Id).Order().ToList()));
                return id;
            }, gerekce: dto.Aciklama, oncekiJson: () => kayit);
        }).RequireAuthorization("Editor");
        // Erken kapamayı geri alma (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 4). Önizleme uyarıdaki geri gelecek taksit
        // sayısını verir: istemci bunu hesaplayamaz, çünkü elle iptal edilmiş taksit kapamanın iptalinden ayırt edilemez.
        api.MapGet("/krediler/{id:int}/erken-kapama-geri-al", (int id, KasaDbContext db) => View(db, () =>
        {
            Require(db.Krediler.Any(k => k.Id == id), "Kredi bulunamadı.", 404);
            ManagedLoan(db, id);
            var (kapama, geriGelenler) = KapamaGeriAlmaPlani(db, id);
            return new KrediKapamaGeriAlDto(kapama.Id, kapama.Tarih, kapama.Tutar, geriGelenler.Count);
        })).RequireAuthorization("Editor");
        // Geri alma her zaman yapılabilir (sahibinin kararı A): kapama ödemesi ve geri gelen taksitlerin kasa etkisi taksitlerden türer,
        // kapalı aya dokunan değişikliği ay kilidi (AyKilidiKurallari) reddeder.
        api.MapPost("/krediler/{id:int}/erken-kapama-geri-al", (int id, KrediKapamaGeriAlYaz dto, KasaDbContext db) => Change(db, false, id, dto.Surum, dto.IstekId, "KrediKapamaGeriAl", dto, () =>
        {
            ManagedLoan(db, id);
            Text(dto.Aciklama);
            var (kapama, geriGelenler) = KapamaGeriAlmaPlani(db, id);
            foreach (var taksit in geriGelenler)
                taksit.Iptal = false;
            db.TakipKrediTaksitler.Remove(kapama);
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapPost("/krediler/{id:int}/gecis-onizleme", (int id, KrediGecisYaz dto, KasaDbContext db) => View(db, () => LoanPreview(db, id, dto))).RequireAuthorization("Editor");
        api.MapPost("/krediler/{id:int}/gecis", (int id, KrediGecisYaz dto, KasaDbContext db) => Change(db, false, id, dto.Surum, dto.IstekId, "KrediGecis", dto, () =>
        {
            LoanPreview(db, id, dto);
            Require(dto.Onay, "Geçiş önizlemesi onaylanmalı.");
            var loan = db.Krediler.Single(k => k.Id == id);
            db.TakipKrediler.Add(new() { KrediId = id, Baslangic = dto.Baslangic, EskiKayit = true, MevcutKredi = true, KanalIdleriJson = Json(dto.KanalIdleri.Order()), CekimPaylariJson = Json(EsitPaylar(dto.KanalIdleri, loan.CekilenTutar)) });
            db.SaveChanges();
            decimal cumulative = 0;
            foreach (var (t, i) in KrediTuretici.TaksitGiderleri(loan.ToCore()).Select((t, i) => (t, i)))
                if (t.Tarih >= dto.Baslangic)
                {
                    db.TakipKrediTaksitler.Add(new() { KrediId = id, No = i + 1, Tarih = t.Tarih, Tutar = t.TutarTl, DagilimJson = Json(EsitPaylar(dto.KanalIdleri, t.TutarTl, cumulative)) });
                    cumulative += t.TutarTl;
                }
            return id;
        }, gerekce: dto.Aciklama)).RequireAuthorization("Editor");
        api.MapDelete("/krediler/{id:int}", (int id, [Microsoft.AspNetCore.Mvc.FromBody] KrediSilYaz dto, KasaDbContext db) => KrediSil(db, id, dto))
            .RequireAuthorization("Editor");
    }

    /// <summary>Kredi silme (docs/specs/2026-11-30-kredi-silme.md): yanlış girilen kredi gerekçeyle silinir; taksit planı, takip kaydı,
    /// hesap hareketi ve kredi kalkar (kasa etkisi bunlardan türediği için onunla birlikte kalkar), krediye ait bildirimler iptal olur.
    /// Denetim bağlamı silinen her satırı gerekçeyle yazar. Kilitli döneme etkisi olan kredi ay kilidinde (AyKilidiKurallari) reddedilir.
    /// Eski sürümden kalan gerçek ödeme kaydı (KrediTaksitOdeme → İşlem) olan kredi silinmez: o ödemeler ayrı gider kayıtlarıdır.</summary>
    private static IResult KrediSil(KasaDbContext db, int id, KrediSilYaz dto) => Safe(() => AlisEndpoints.Mutate(db, () =>
    {
        Require(!string.IsNullOrWhiteSpace(dto.Aciklama) && dto.Aciklama.Length <= 2000, "Silme nedenini yazın.");
        using var denetim = db.Denetle(dto.Aciklama.Trim(), dto.IstekId);
        var ozet = FinansHesaplari.Ozet(new { id, dto.Aciklama });
        if (FinansHesaplari.Tekrar(db, dto.IstekId, "KrediSil", ozet, _ => Results.NoContent()) is { } tekrar)
            return tekrar;
        var kredi = db.Krediler.SingleOrDefault(k => k.Id == id);
        Require(kredi is not null, "Kredi bulunamadı.", 404);
        var takip = db.TakipKrediler.SingleOrDefault(t => t.KrediId == id);
        Require(dto.Surum == (takip?.Surum ?? 0), "Kayıt değişmiş. Yenileyip tekrar deneyin.", 409);
        Require(!db.KrediTaksitOdemeler.Any(o => o.KrediId == id),
            "Bu kredinin eski sürümden kalan ödeme kayıtları var; silinemez. Krediyi arşivleyin.", 409);
        db.TakipKrediTaksitler.RemoveRange(db.TakipKrediTaksitler.Where(t => t.KrediId == id).ToList());
        if (takip is not null)
            db.TakipKrediler.Remove(takip);
        db.HesapHareketler.RemoveRange(db.HesapHareketler.Where(h => h.KrediId == id).ToList());
        // Bildirimin Tur'u olay türüdür ("Taksit", "Hata"); krediyle bağı hedefidir. Günlük yenileme yalnız bugünü uzlaştırdığından
        // önceki günlerin hatırlatmaları da burada iptal edilir.
        var hedef = Servisler.BildirimTakvimi.KrediHedefi(id);
        foreach (var bildirim in db.Set<BildirimEntity>().Where(b => b.Hedef == hedef && !b.Iptal).ToList())
            bildirim.Iptal = true;
        db.Krediler.Remove(kredi!);
        FinansHesaplari.IstekKaydet(db, dto.IstekId, "KrediSil", ozet, id);
        db.SaveChanges();
        return Results.NoContent();
    }));

    /// <summary>Erken kapamayı geri alma planı (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 4). Etkin kapama, iptal edilmemiş ve
    /// notu <see cref="KrediNotlari.ErkenKapama"/> ile başlayan taksitlerden No'su en büyük olandır: üst üste kapamada ikincisi birincinin
    /// kapama taksidini de iptal ettiğinden önce ikincisi, sonra birincisi geri alınır. Kapamanın iptal ettikleri kapama isteğinin
    /// kaydından (<see cref="KrediKapamaKaydi"/>) okunur; kaydı olmayan sürüm öncesi kapamada denetim izinden
    /// (<see cref="DenetimOkuma.AyniIstekteIptalEdilenler{TVarlik}"/>). Geri gelenler listedeki ve hâlâ iptal edilmiş taksitlerdir: sonradan
    /// elle geri açılan taksit sayılmaz, ona dokunulmaz.</summary>
    private static (TakipKrediTaksitEntity Kapama, List<TakipKrediTaksitEntity> GeriGelenler) KapamaGeriAlmaPlani(KasaDbContext db, int krediId)
    {
        var taksitler = db.TakipKrediTaksitler.Where(t => t.KrediId == krediId).ToList();
        var kapama = taksitler.Where(t => !t.Iptal && t.Not is not null && t.Not.StartsWith(KrediNotlari.ErkenKapama, StringComparison.Ordinal)).MaxBy(t => t.No);
        Require(kapama is not null, "Bu kredinin geri alınacak erken kapaması yok.", 409);
        var liste = db.FinansIstekler.AsNoTracking().Where(x => x.Tur == "KrediKapat" && x.SonucId == krediId && x.OncekiJson != null)
                .OrderByDescending(x => x.Id).Select(x => x.OncekiJson!).AsEnumerable()
                .Select(KapamaKaydi).FirstOrDefault(k => k?.KapamaTaksitId == kapama.Id)?.IptalEdilenler
            ?? DenetimOkuma.AyniIstekteIptalEdilenler<TakipKrediTaksitEntity>(db, kapama.Id, taksitler.Select(t => t.Id).ToList());
        Require(liste is { Count: > 0 }, "Bu kapamanın iptal ettiği taksitler bulunamadı; taksitleri tek tek düzeltin.", 409);
        var iptalEdilenler = liste.ToHashSet();
        return (kapama, taksitler.Where(t => t.Iptal && iptalEdilenler.Contains(t.Id)).OrderBy(t => t.No).ToList());

        // Bozuk kayıt bulunmamış sayılır (denetim izine düşülür).
        static KrediKapamaKaydi? KapamaKaydi(string json)
        {
            try
            { return JsonSerializer.Deserialize<KrediKapamaKaydi>(json); }
            catch (JsonException) { return null; }
        }
    }

    /// <summary>Yeni kartla birlikte girilen açılış borcu harcamasının açıklaması (POST /kartlar).</summary>
    internal const string AcilisBorcuAciklamasi = "Açılış borcu";

    /// <summary>Kredi kartı silme (docs/specs/2026-11-30-kredi-karti-silme.md): yanlış girilen takipteki kart gerekçeyle silinir. Kart,
    /// takip kaydı, açılış borcu, ekstreler ve iptal edilmiş hareketler (taksitleri, iade hesapları, avans dağıtımları) kalkar; karta
    /// ait bildirimler iptal olur. Etkin kaydı ya da kullanıcının kaldıramadığı bağı olan kart silinmez (<see cref="KartSilmeEngeli"/>).
    /// Kartın kasa etkisi yalnız iptal edilmemiş ödemelerden doğar: engel denetiminden geçen kartın silinmesi kasayı değiştirmez.
    /// PDF ekstre geçmişi (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 1) kartla aynı işlemde kalkar: kartın kendi ekstre
    /// belgeleri bütün satırları, yok sayılan satırları ve yapay zekâ önerileriyle silinir; belgelerin yapay zekâ çağrıları aylık harcama
    /// sınırının kaydı olarak belgesiz kalır. Başka belgede karta yabancı anahtarla bağlı satır (banka ekstresindeki kart ödemesi) engelden
    /// geçtiyse iptal edilmiştir: belgesinde kalır, karta bağı boşalır. Yalnız eşleşmeyle bağlı satıra dokunulmaz. PDF dosyaları silinmez;
    /// başvurusuz kalanları yedek bakımı temizler. Silinecek ya da değişecek satır kapalı aydaysa kart silinmez (<see cref="KartEkstreKilidi"/>).
    /// Denetim bağlamı silinen her satırı gerekçeyle yazar; takip başlangıcı kilitli döneme düşen kart ay kilidinde (AyKilidiKurallari)
    /// reddedilir. Takipte olmayan eski kart bu uçtan silinmez (eski kart ucu kendi kurallarıyla durur).</summary>
    private static IResult KartSil(KasaDbContext db, int id, KartSilYaz dto) => Safe(() => AlisEndpoints.Mutate(db, () =>
    {
        Require(!string.IsNullOrWhiteSpace(dto.Aciklama) && dto.Aciklama.Length <= 2000, "Silme nedenini yazın.");
        using var denetim = db.Denetle(dto.Aciklama.Trim(), dto.IstekId);
        var ozet = FinansHesaplari.Ozet(new { id, dto.Aciklama });
        if (FinansHesaplari.Tekrar(db, dto.IstekId, "KartSil", ozet, _ => Results.NoContent()) is { } tekrar)
            return tekrar;
        var kart = db.KrediKartlari.SingleOrDefault(k => k.Id == id);
        Require(kart is not null, "Kart bulunamadı.", 404);
        var takip = db.TakipKartlar.SingleOrDefault(t => t.KrediKartiId == id);
        Require(dto.Surum == (takip?.Surum ?? 0), "Kayıt değişmiş. Yenileyip tekrar deneyin.", 409);
        Require(takip is not null, "Bu kart yeni takipte değil; eski kartlar bu ekrandan silinmez.", 409);
        var harcamalar = db.TakipHarcamalar.Where(h => h.KrediKartiId == id).ToList();
        var odemeler = db.TakipKartOdemeler.Where(p => p.KrediKartiId == id).ToList();
        if (KartSilmeEngeli(db, takip, harcamalar, odemeler) is { } engel)
            Require(false, engel, 409);
        var harcamaIds = harcamalar.Select(h => h.Id).ToArray();
        var odemeIds = odemeler.Select(p => p.Id).ToArray();
        var belgeler = db.EkstreBelgeler.Where(b => b.KartId == id).ToList();
        var belgeIds = belgeler.Select(b => b.Id).ToArray();
        var kendiSatirlar = db.EkstreKayitlar.Where(k => belgeIds.Contains(k.BelgeId)).ToList();
        var bagliSatirlar = db.EkstreKayitlar.Where(k => !belgeIds.Contains(k.BelgeId) && (k.KrediKartiId == id
            || k.KartHarcamaId != null && harcamaIds.Contains(k.KartHarcamaId.Value) || k.KartOdemeId != null && odemeIds.Contains(k.KartOdemeId.Value))).ToList();
        if (KartEkstreKilidi(db, takip, [.. kendiSatirlar, .. bagliSatirlar]) is { } kilit)
            Require(false, kilit, 409);
        foreach (var satir in bagliSatirlar)
            (satir.KrediKartiId, satir.KartHarcamaId, satir.KartOdemeId) = (null, null, null);
        db.YapayZekaOneriler.RemoveRange(db.YapayZekaOneriler.Where(o => belgeIds.Contains(o.BelgeId)).ToList());
        foreach (var cagri in db.YapayZekaCagrilar.Where(c => c.BelgeId != null && belgeIds.Contains(c.BelgeId.Value)).ToList())
            cagri.BelgeId = null;
        db.EkstreYokSayilanlar.RemoveRange(db.EkstreYokSayilanlar.Where(y => belgeIds.Contains(y.BelgeId)).ToList());
        db.EkstreKayitlar.RemoveRange(kendiSatirlar);
        db.EkstreBelgeler.RemoveRange(belgeler);
        db.TakipAvansTahsisleri.RemoveRange(db.TakipAvansTahsisleri.Where(t => odemeIds.Contains(t.OdemeId) || odemeIds.Contains(t.KaynakOdemeId)).ToList());
        db.TakipIadeHesaplari.RemoveRange(db.TakipIadeHesaplari.Where(x => harcamaIds.Contains(x.HarcamaId)).ToList());
        db.TakipKartTaksitler.RemoveRange(db.TakipKartTaksitler.Where(t => harcamaIds.Contains(t.HarcamaId)).ToList());
        db.TakipHarcamalar.RemoveRange(harcamalar);
        db.TakipKartOdemeler.RemoveRange(odemeler);
        db.TakipEkstreler.RemoveRange(db.TakipEkstreler.Where(e => e.KrediKartiId == id).ToList());
        db.TakipKartlar.Remove(takip);
        // Bildirimin Tur'u olay türüdür ("Kesim", "SonOdeme", "Hata"); kartla bağı hedefidir. Günlük yenileme yalnız bugünü
        // uzlaştırdığından önceki günlerin bildirimleri de burada iptal edilir.
        var hedef = Servisler.BildirimTakvimi.KartHedefi(id);
        foreach (var bildirim in db.Set<BildirimEntity>().Where(b => b.Hedef == hedef && !b.Iptal).ToList())
            bildirim.Iptal = true;
        db.KrediKartlari.Remove(kart!);
        FinansHesaplari.IstekKaydet(db, dto.IstekId, "KartSil", ozet, id);
        // Ekstre satırları ve ekstreden gelen kayıtlar yalnız ekstre değişikliği olarak yazılabilir (EkstreKaynakKurallari).
        db.EkstreDegisikligi = true;
        try
        { db.SaveChanges(); }
        finally { db.EkstreDegisikligi = false; }
        return Results.NoContent();
    }));

    /// <summary>Kart silmenin PDF satırı ön denetimi: ekstre satırının ay kilidi satır tarihine göredir (AyKilidiKurallari) ve kart
    /// silinirken satır silinir ya da karta bağı boşalır. Her PDF satırı kartın başlangıcından sonradır ve takip kaydının silinmesi de
    /// başlangıç kapalı aydaysa reddedilir; bu yüzden kapalı aya düşen satır varsa ileti en eski kapalı satırın ve kart başlangıcının
    /// erken olanının ayını adlandırır (kullanıcı hangi ayı açacağını görür); yoksa null.</summary>
    private static string? KartEkstreKilidi(KasaDbContext db, TakipKartEntity takip, IReadOnlyCollection<EkstreKayitEntity> satirlar)
    {
        if (db.AyKilidi.AsNoTracking().Select(k => k.KilitliSonTarih).Single() is not { } son
            || satirlar.Where(k => k.Tarih <= son).Select(k => (DateOnly?)k.Tarih).Min() is not { } enEski)
            return null;
        var acilacak = enEski < takip.Baslangic ? enEski : takip.Baslangic;
        var ay = WebPosOranlari.AyAdi(acilacak.Year, acilacak.Month);
        return $"Kart silinemez: PDF İçe Aktarma'daki ekstre satırları kapalı aylarda. Kart {ay} ayında açıldığı için önce {ay} ayını gerekçeyle açın.";
    }

    /// <summary>Kartın silinmesini engelleyen neden (409 iletisi); engel yoksa null. Önce kullanıcının kaldıramadığı bağlar (sahibinin
    /// kararı: eski sürüm kart ödemesi, takip başlangıcından önceki eski gider), sonra önce kaldırılması gereken etkin kayıtlar tek
    /// iletide, yapılacak sırayla: ödeme, PDF İçe Aktarma satırı, kartla alış ödemesi, kartla girilen gider, eski borç devri, kart hareketi
    /// (iade ve faiz/masraf dahil). PDF ekstre geçmişi engel değildir (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 1): etkin PDF
    /// satırı, kartın harcamasını ya da ödemesini kaydetmiş ya da başka belgede (banka ekstresi) karta bağlı iptal edilmemiş satırdır.
    /// Ekstreden gelen kayıt Harcamalar ve Ödemeler sekmelerinden iptal edilemediğinden (EkstreKaynakKurallari) satır olarak sayılır,
    /// ödeme ya da kart hareketi olarak sayılmaz. Kartın kendi belgesindeki kayıt üretmemiş satır (eşleştirme) belgeyle silinir, engel
    /// değildir. Açılış borcu kartındır, engel değildir: ödenmedikçe kasa etkisi yoktur, ödemesi engeldir. Kilitli avans dağıtımı ayrıca
    /// sayılmaz: avansı yatıran ödeme iptal edilince birlikte iptal olur.</summary>
    private static string? KartSilmeEngeli(KasaDbContext db, TakipKartEntity takip, IReadOnlyList<TakipHarcamaEntity> harcamalar, IReadOnlyList<TakipKartOdemeEntity> odemeler)
    {
        var id = takip.KrediKartiId;
        if (db.KartOdemeler.Any(o => o.KrediKartiId == id))
            return "Bu kartın eski sürümden kalan ödeme kayıtları var; silinemez. Kartı yeni kullanıma kapatın.";
        var bagliGiderler = harcamalar.Where(h => h.IslemId is not null).Select(h => h.IslemId!.Value).ToArray();
        var giderler = db.Islemler.AsNoTracking().Where(i => i.KrediKartiId == id || bagliGiderler.Contains(i.Id)).Select(i => new { i.Id, i.Tarih }).ToList();
        if (giderler.Any(i => i.Tarih < takip.Baslangic))
            return "Bu kartın takip başlangıcından önceki eski giderleri var; geçmiş kasa etkisi korunduğundan kart silinemez. Kartı yeni kullanıma kapatın.";
        var harcamaIds = harcamalar.Select(h => h.Id).ToArray();
        var odemeIds = odemeler.Select(p => p.Id).ToArray();
        var pdfSatirlari = db.EkstreKayitlar.AsNoTracking().Where(k => !k.Iptal && (k.KartHarcamaId != null && harcamaIds.Contains(k.KartHarcamaId.Value)
                || k.KartOdemeId != null && odemeIds.Contains(k.KartOdemeId.Value)
                || k.KrediKartiId == id && !db.EkstreBelgeler.Any(b => b.Id == k.BelgeId && b.KartId == id)))
            .Select(k => new { k.KartHarcamaId, k.KartOdemeId }).ToList();
        var pdfHarcamalari = pdfSatirlari.Where(k => k.KartHarcamaId is not null).Select(k => k.KartHarcamaId!.Value).ToHashSet();
        var pdfOdemeleri = pdfSatirlari.Where(k => k.KartOdemeId is not null).Select(k => k.KartOdemeId!.Value).ToHashSet();
        var yapilacaklar = new List<string>();
        var dagitimKaynaklari = db.TakipAvansTahsisleri.Where(t => odemeIds.Contains(t.OdemeId)).ToDictionary(t => t.OdemeId, t => t.KaynakOdemeId);
        var etkinOdemeler = odemeler.Where(p => !p.Iptal).Select(p => p.Id).ToHashSet();
        var odemeSayisi = etkinOdemeler.Count(p => !pdfOdemeleri.Contains(p) && !(dagitimKaynaklari.TryGetValue(p, out var kaynak) && etkinOdemeler.Contains(kaynak)));
        if (odemeSayisi > 0)
            yapilacaklar.Add($"{odemeSayisi} ödemeyi Ödemeler sekmesinden gerekçeyle iptal edin");
        if (pdfSatirlari.Count > 0)
            yapilacaklar.Add($"{pdfSatirlari.Count} ekstre satırını PDF İçe Aktarma bölümünden gerekçeyle iptal edin");
        var giderIds = giderler.Select(i => i.Id).ToArray();
        var alisOdemeleri = db.AlisOdemeler.Where(o => giderIds.Contains(o.IslemId)).Select(o => new { o.IslemId, o.AlisId }).ToList();
        if (alisOdemeleri.Count > 0)
            yapilacaklar.Add($"{alisOdemeleri.Count} alış ödemesini (Alış {Kimlikler(alisOdemeleri.Select(o => o.AlisId))}) Alışlar ekranından iptal edin");
        var kartGiderleri = giderIds.Except(alisOdemeleri.Select(o => o.IslemId)).ToList();
        if (kartGiderleri.Count > 0)
            yapilacaklar.Add($"{kartGiderleri.Count} gideri (Gider {Kimlikler(kartGiderleri)}) İşlemler ekranından silin");
        // Gidere bağlı harcama (IslemId) gideriyle birlikte kalkar; yukarıda gider olarak sayıldı.
        int? acilisId = null;
        if (!takip.EskiKayit && harcamalar.MinBy(h => h.Id) is { } ilk && AcilisBorcuMu(takip, ilk))
            acilisId = ilk.Id;
        var etkin = harcamalar.Where(h => !h.Iptal && h.IslemId is null && h.Id != acilisId && !pdfHarcamalari.Contains(h.Id)).ToList();
        if (etkin.Any(DevirMi))
            yapilacaklar.Add("eski borç devrini Kartı düzenle bölümünden kalan borcu 0 yazarak düzeltin");
        var hareketSayisi = etkin.Count(h => !DevirMi(h));
        if (hareketSayisi > 0)
            yapilacaklar.Add($"{hareketSayisi} kart hareketini Harcamalar sekmesinden gerekçeyle iptal edin");
        return yapilacaklar.Count == 0 ? null : "Kart silinemez; önce " + string.Join("; ", yapilacaklar) + ".";

        static bool AcilisBorcuMu(TakipKartEntity takip, TakipHarcamaEntity h) => h.Aciklama == AcilisBorcuAciklamasi && h.Tarih == takip.Baslangic
            && h.IslemId is null && h.KaynakHarcamaId is null && h.KasadaOncedenSayilanTutar == 0;
        static bool DevirMi(TakipHarcamaEntity h) => h.Aciklama == KartGecisHesabi.DevirAciklamasi && h.KaynakHarcamaId is null && h.IslemId is null;
        static string Kimlikler(IEnumerable<int> ids)
        {
            var liste = ids.Distinct().Order().ToList();
            return string.Join(", ", liste.Take(5).Select(i => $"#{i}")) + (liste.Count > 5 ? ", …" : "");
        }
    }
    private static TakipGecisDto CardPreview(KasaDbContext db, int id, KartGecisYaz d)
    {
        Require(db.KrediKartlari.Any(k => k.Id == id), "Kart bulunamadı.", 404);
        Require(!db.TakipKartlar.Any(k => k.KrediKartiId == id), "Kart zaten yeni takipte.", 409);
        Date(d.Baslangic);
        Require(d.Baslangic >= Bugun, "Geçiş tarihi bugün veya sonrası olmalı.");
        Money(d.KalanBorc, true);
        Money(d.KasadaOncedenSayilanTutar);
        Require(d.KasadaOncedenSayilanTutar <= Math.Max(0, d.KalanBorc), "Önceden sayılan tutar kalan borcu aşamaz.");
        Text(d.Aciklama);
        ValidateShares(db, d.Dagilimlar, Math.Abs(d.KalanBorc));
        Require(!db.Islemler.Any(i => i.KrediKartiId == id && i.Tarih >= d.Baslangic), "Geçiş tarihinden sonraki mevcut harcamaları kapsamayacak bir başlangıç seçin; açık borcu bu tarihte doğrulayın.", 409);
        // Yeni kuralda başlangıçtan önceki her eski gider, bugüne düşen dahil, eski ay sonu
        // kuralıyla aynen düşmeye devam eder; aynı gün geçiş engeli bu yüzden gerekmez.
        var s = KartGecisHesabi.Hesapla(db, id, d.Baslangic, d.KalanBorc, Bugun);
        var fark = d.KasadaOncedenSayilanTutar - s.OnerilenKasadaSayilanTutar;
        var opening = db.KrediKartlari.AsNoTracking().Where(c => c.Id == id).Select(c => c.Borc).Single();
        var minimum = KartGecisHesabi.EnAzKasadaSayilanTutar(s, opening);
        var notes = new List<string>
        {
            "Eski satırlar ve geçiş öncesi kasa sonuçları korunur. Geçişten sonraki kart harcamaları ay sonunda düşmez; yalnız kaydedilen ödemeler kasadan düşer.",
            $"Sistem kart borcu {Tl(s.SistemKartBorcu)} (açılış borcu + eski kart giderleri − eski kart ödemeleri); girilen kalan borç {Tl(d.KalanBorc)}.",
            // Başlangıç ileri tarihteyse bu giderlerin bir kısmının ay sonu henüz gelmemiştir.
            $"Başlangıçtan önce eski ay sonu kuralıyla kasadan düşen/düşecek kart gideri: {Tl(s.EskiKuraldaIslenenTutar)}."
                + (s.BaslangicaKadarDusecekTutar != 0 ? $" Bunun {Tl(s.BaslangicaKadarDusecekTutar)} kısmı henüz düşmedi; bugün ile başlangıç arasındaki ay sonlarında düşecek." : ""),
        };
        if (s.SonBekleyenDusumTarihi is { } last)
            notes.Add($"{Tl(s.BekleyenEskiDusumTutari)} eski kart gideri eski kuralla {last.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture)} tarihine kadar ay sonlarında düşmeye devam eder.");
        notes.Add($"Önerilen kasada önceden sayılan tutar: {Tl(s.OnerilenKasadaSayilanTutar)} (kalan borç ile sistem kart borcunun küçüğü). Bu kısım ödendiğinde kasadan tekrar düşmez.");
        if (opening != 0)
            notes.Add($"Kartın açılış borcu ({Tl(opening)}) eski modelde kasadan hiç düşmedi; önerilen tutar onu da sayılmış kabul eder. Bu borç kasadan ayrıca ödenecekse tutarı en çok bu kadar azaltın.");
        // Önerilenin altı ödemede kasadan düşer; açılış borcu dışındaki kısım eski kuralla zaten düşmüş/düşecek
        // borcun ikinci düşümüdür (eski Windows istemcisi tutarı varsayılan 0 gönderir).
        if (d.KasadaOncedenSayilanTutar < minimum)
            notes.Add($"Girilen tutar önerilenin {Tl(-fark)} altında{(opening > 0 ? $"; açılış borcu bunun en çok {Tl(opening)} kadarını açıklar" : "")}. Aşan kısım eski kuralla düşmüş/düşecek borçtur ve ödendiğinde kasadan ikinci kez düşer: geçiş bu tutarla onaylanamaz, en az {Tl(minimum)} girin.");
        else if (fark < 0)
            notes.Add($"Girilen tutar önerilenin {Tl(-fark)} altında: bu tutar ödeme yapıldığında kasadan düşer. Yalnız açılış borcu kasadan ayrıca ödenecekse doğrudur; aksi halde ikinci kez düşer.");
        if (fark > 0)
            notes.Add($"Girilen tutar önerilenin {Tl(fark)} üstünde: bu kısım kasadan hiçbir zaman düşmez; geçiş bu tutarla onaylanamaz.");
        notes.Add("Açılış dağılımını ve tutarları banka/kasa kayıtlarıyla doğrulayın.");
        return new(TakipKaynaklari.Kart, id, d.Baslangic, fark, d.Dagilimlar.Count > 0 ? fark : 0, d.KasadaOncedenSayilanTutar, notes, fark <= 0 && d.KasadaOncedenSayilanTutar >= minimum,
            s.SistemKartBorcu, s.EskiKuraldaIslenenTutar, s.BekleyenEskiDusumTutari, s.SonBekleyenDusumTarihi, s.OnerilenKasadaSayilanTutar, minimum);
    }
    private static string Tl(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) + " TL";
    private static TakipGecisDto LoanPreview(KasaDbContext db, int id, KrediGecisYaz d)
    {
        Require(db.Krediler.Any(k => k.Id == id), "Kredi bulunamadı.", 404);
        Require(!db.TakipKrediler.Any(k => k.KrediId == id), "Kredi zaten yeni takipte.", 409);
        Date(d.Baslangic);
        Require(d.Baslangic >= Bugun, "Geçiş tarihi bugün veya sonrası olmalı.");
        Text(d.Aciklama);
        ValidateChannels(db, d.KanalIdleri);
        Require(!db.KrediTaksitOdemeler.Any(p => p.KrediId == id), "Eski gerçek ödeme bağlantıları ayrıca mutabakat gerektiriyor; otomatik geçiş yapılamaz.", 409);
        if (d.Baslangic == Bugun)
            Require(!KrediTuretici.TaksitGiderleri(db.Krediler.Single(k => k.Id == id).ToCore()).Any(t => t.Tarih == Bugun), "Bugünkü kredi taksidi kasaya işlendi; geçiş için yarın veya sonrası seçin.", 409);
        return new(TakipKaynaklari.Kredi, id, d.Baslangic, 0, 0, 0, ["Geçmiş çekim yeniden kasaya girmez; geçmiş kanal bakiyesi değiştirilmez.", "Başlangıçtan itibaren kalan taksitler seçili sabit kanallara eşit bölünür. Önceki taksitler eski kuralla korunur."], true);
    }
    internal static void ValidateShares(KasaDbContext db, IReadOnlyList<KanalPayYaz>? shares, decimal amount)
    {
        Require(shares is not null && shares.Count <= 100, "En fazla 100 kanal payı girilebilir.");
        foreach (var p in shares!)
        { Require(p is not null, "Boş kanal payı olamaz."); Money(p!.Tutar); }
        Require(shares.Select(p => p.KanalId).Distinct().Count() == shares.Count, "Kanal payları tekil olmalı.");
        var ids = db.Kanallar.Select(k => k.Id).ToHashSet();
        Require(shares.All(p => ids.Contains(p.KanalId)), "Kayıtlı kanal seçin.");
        Require(shares.Count == 0 || shares.Sum(p => p.Tutar) == amount, "Kanal payları toplamı tutara eşit olmalı.");
    }
    private static void ValidateChannels(KasaDbContext db, IReadOnlyList<int>? ids)
    {
        Require(ids is not null && ids.Count is >= 1 and <= 100, "1–100 kanal seçin.");
        var known = db.Kanallar.Select(k => k.Id).ToHashSet();
        Require(ids!.Distinct().Count() == ids.Count && ids.All(known.Contains), "Kayıtlı ve tekil kanallar seçin.");
    }
    private static void ValidateCard(KartTakipYaz d, KasaDbContext db, bool create)
    {
        Text(d.Ad);
        Money(d.Limit);
        Require(d.KesimGunu is >= 1 and <= 31 && d.SonOdemeGunu is >= 1 and <= 31, "Gün 1–31 olmalı.");
        if (!create)
            return;
        Date(d.AcilisTarihi);
        Money(d.AcilisBorc, true);
        Require(d.AcilisTarihi >= db.Ayarlar.Select(a => a.TakipBaslangic).First(), "Açılış takip başlangıcından önce olamaz.");
        ValidateShares(db, d.AcilisDagilimlari, Math.Abs(d.AcilisBorc));
    }
    internal static void ValidatePayment(KasaDbContext db, int id, KartTakipOdemeYaz d)
    {
        var track = ManagedCard(db, id);
        Date(d.Tarih);
        Money(d.Tutar);
        Require(d.Tutar > 0 && d.Tarih >= track.Baslangic && d.Tarih <= Bugun, "Ödeme pozitif ve takip başlangıcı ile bugün arasında olmalı.");
        Text(d.Not, false);
        Require(d.EkstreId is null || db.TakipEkstreler.Any(e => e.Id == d.EkstreId && e.KrediKartiId == id), "Bu karta ait ekstre seçin.");
    }
    internal static TakipKartEntity ManagedCard(KasaDbContext db, int id) { var t = db.TakipKartlar.SingleOrDefault(t => t.KrediKartiId == id); Require(t is not null, "Bu eski kart için önce geçiş önizlemesini onaylayın.", 409); return t!; }
    private static TakipKrediEntity ManagedLoan(KasaDbContext db, int id) { var t = db.TakipKrediler.SingleOrDefault(t => t.KrediId == id); Require(t is not null, "Bu eski kredi için önce geçiş önizlemesini onaylayın.", 409); return t!; }
    /// <summary>Takip özeti: kartlar ve krediler bir kez hesaplanır, olaylar aynı DTO'lardan türetilir (ikinci hesap yok).
    /// Olay süzgeci: önümüzdeki <paramref name="days"/> gün ve ödenmemiş geciken kart son ödemeleri.</summary>
    internal static TakipOzetDto Ozet(TakipHesapBaglami b, int days)
    {
        Require(days is >= 1 and <= 366, "Gün 1–366 olmalı.");
        var db = b.Db;
        var today = b.Bugun;
        var cards = db.KrediKartlari.Select(k => k.Id).ToList().Select(id => Kart(b, id)).ToList();
        var debts = cards.SelectMany(c => c.KanalKartBorclari ?? []).GroupBy(p => p.KanalId)
            .OrderBy(g => g.Key is null).ThenBy(g => g.Key)
            .Select(g => new TakipKanalPayi(g.Key, g.First().Kanal, g.Sum(p => p.Tutar))).ToList();
        var loans = db.Krediler.Select(k => k.Id).ToList().Select(id => Kredi(b, id)).ToList();
        var events = TakipOlaylari(b, cards.ToDictionary(c => c.Id), loans.ToDictionary(l => l.Id));
        return new TakipOzetDto(today, cards.Sum(c => Math.Max(0, c.Borc)), loans.Sum(l => l.KalanPlanliOdeme),
            events.Where(e => (e.Tarih >= today && e.Tarih <= today.AddDays(days))
                || (e.Kaynak == TakipKaynaklari.Kart && e.Tur == TakipOlayTurleri.SonOdeme && e.Tutar > 0 && e.Tarih < today)).OrderBy(e => e.Tarih).ToList(),
            debts, cards.Sum(c => Math.Max(0, -c.Borc)));
    }
    /// <summary>Salt okunur uç (GET ve önizlemeler): tutarlı okuma anlık görüntüsü, yazma kilidi ve Sync yok. Takip
    /// kayıtları yazma yollarının sonunda, tarihe bağlı ekstreler bakım adımında yazılır (okumada türetilir).</summary>
    internal static IResult View(KasaDbContext db, Func<object> read) => Safe(() => AlisEndpoints.Oku(db, () => Results.Ok(read())));
    internal static IResult View(KasaDbContext db, Func<TakipHesapBaglami, object> read, CancellationToken ct) =>
        Safe(() => AlisEndpoints.Oku(db, () => Results.Ok(read(new TakipHesapBaglami(db, ct)))));
    /// <summary>Silinmiş kartın ya da kredinin eski isteği tekrar gelince dönen 409 iletisi.</summary>
    internal const string SilinmisKayitIletisi = "Bu kayıt silinmiş.";
    /// <param name="gerekce">Ucun zorunlu tuttuğu açıklama: atılmaz, bu isteğin bütün değişikliklerinin denetim olayına
    /// (önceki/yeni değerle) istek kimliğiyle birlikte yazılır ve GET /api/denetim ile okunur.</param>
    /// <param name="oncekiJson">Verilirse <paramref name="edit"/> bittikten sonra çağrılır; döndürdüğü metin istek kaydının OncekiJson alanına yazılır (geri alma izi).</param>
    private static IResult Change(KasaDbContext db, bool card, int id, int? version, Guid requestId, string kind, object payload, Func<int> edit, string? gerekce = null, Func<string?>? oncekiJson = null) => Safe(() => AlisEndpoints.Mutate(db, () =>
    {
        using var denetim = db.Denetle(gerekce, requestId);
        var node = JsonSerializer.SerializeToNode(payload)!;
        void RemoveVersion(JsonNode? n)
        { if (n is JsonObject o) { o.Remove("Surum"); foreach (var child in o.ToArray()) RemoveVersion(child.Value); } else if (n is JsonArray a) foreach (var child in a) RemoveVersion(child); }
        RemoveVersion(node);
        var digest = FinansHesaplari.Ozet(new { id, payload = node.ToJsonString() });
        Sync(db);
        if (FinansHesaplari.Tekrar(db, requestId, kind, digest, key => (card ? db.KrediKartlari.Any(k => k.Id == key) : db.Krediler.Any(k => k.Id == key))
                ? Results.Ok(card ? (object)Kart(db, key) : Kredi(db, key))
                : Results.Json(new { hata = SilinmisKayitIletisi }, statusCode: 409)) is { } replay)
            return replay;
        if (id != 0)
        {
            Require(card ? db.KrediKartlari.Any(k => k.Id == id) : db.Krediler.Any(k => k.Id == id), "Kayıt bulunamadı.", 404);
            var current = card ? db.TakipKartlar.Where(t => t.KrediKartiId == id).Select(t => (int?)t.Surum).SingleOrDefault() : db.TakipKrediler.Where(t => t.KrediId == id).Select(t => (int?)t.Surum).SingleOrDefault();
            Require(version == (current ?? 0), "Kayıt değişmiş. Yenileyip tekrar deneyin.", 409);
        }
        var resultId = edit();
        if (card)
            db.TakipKartlar.Single(t => t.KrediKartiId == resultId).Surum++;
        else
            db.TakipKrediler.Single(t => t.KrediId == resultId).Surum++;
        FinansHesaplari.IstekKaydet(db, requestId, kind, digest, resultId, oncekiJson?.Invoke());
        db.SaveChanges();
        Sync(db);
        return Results.Ok(card ? (object)Kart(db, resultId) : Kredi(db, resultId));
    }));
    internal static IResult Safe(Func<IResult> run) { try { return run(); } catch (TakipHatasi e) { return Results.Json(new { hata = e.Message }, statusCode: e.Status); } }
    private sealed class TakipHatasi(int status, string message) : Exception(message) { public int Status => status; }
    /// <summary>İletisi kullanıcıya gösterilen takip hatasının HTTP durumu; başka istisnada null.</summary>
    internal static int? Hata(Exception e) => (e as TakipHatasi)?.Status;
    internal static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool valid, string message, int status = 400) { if (!valid) throw new TakipHatasi(status, message); }
    private static void Money(decimal value, bool signed = false) => Require(value >= (signed ? -999_999_999_999.99m : 0) && value <= 999_999_999_999.99m && decimal.Round(value, 2) == value, "Tutar kuruş hassasiyetinde ve izin verilen sınırda olmalı.");
    private static void Date(DateOnly value) => Require(value != default && value.Year <= 9990, "Geçerli tarih seçin.");
    private static void Text(string? value, bool required = true) => Require((!required || !string.IsNullOrWhiteSpace(value)) && (value?.Length ?? 0) <= 2000, "Açıklama/ad boş olamaz ve 2000 karakteri aşamaz.");
}
