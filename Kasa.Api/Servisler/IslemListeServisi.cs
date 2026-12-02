using Kasa.Api.Data;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api.Servisler;

public record IslemOkuDto(
    int Id, DateOnly Tarih, string Cari, decimal TutarTl, string Kanal, int? KanalId,
    GiderTipi Tip, string? Not, int? KrediKartiId, int? AlisId = null, bool DagilimBekliyor = false, int? AylikGiderOdemeId = null, int? EkstreKayitId = null,
    int Surum = 0, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? GiderTuru = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ErpCari = null);

public record IslemSayfasi(IReadOnlyList<IslemOkuDto> Kayitlar, string? SonrakiImlec, bool DevamVar);

/// <summary>Gerçek giderleri tek satır olarak, alışın güncel ödeme dağılımıyla gösterir.</summary>
public class IslemListeServisi
{
    public const int VarsayilanSayfa = 100;
    public const int EnBuyukSayfa = 200;
    private const int TaramaGrubu = 200;
    private readonly KasaDbContext _db;

    public IslemListeServisi(KasaDbContext db) => _db = db;

    /// <summary>Liste süzgecindeki tür kodu geçerli mi: boş (süzgeç yok), <see cref="GiderTurleri.BelirlenmemisSuzgeci"/> ya da bilinen bir tür.</summary>
    public static bool GiderTuruSuzgeciGecerli(string? giderTuru) =>
        string.IsNullOrEmpty(giderTuru) || giderTuru == GiderTurleri.BelirlenmemisSuzgeci || GiderTuruListesi.Tumu.Contains(giderTuru);

    private static IQueryable<IslemEntity> TureGore(IQueryable<IslemEntity> query, string? giderTuru) =>
        string.IsNullOrEmpty(giderTuru) ? query
        : giderTuru == GiderTurleri.BelirlenmemisSuzgeci ? query.Where(i => i.GiderTuru == null)
        : query.Where(i => i.GiderTuru == giderTuru);

    public IReadOnlyList<IslemOkuDto> Liste(DateOnly? baslangic, DateOnly? bitis, string? kanal, string? cari, string? giderTuru = null)
    {
        // Başlık, kalem ve ödeme sorguları aynı onay/iadeyi görmeli: salt okunur anlık görüntü, yazma kilidi yok.
        using var snapshot = _db.OkumaBaslat();
        return ListeIcerik(baslangic, bitis, kanal, cari, null, giderTuru);
    }

    /// <summary>Derin bağlantıda tek gider; listeyle aynı alış/ekstre/aylık gider gösterimini kullanır.</summary>
    public IslemOkuDto? Oku(int id)
    {
        using var snapshot = _db.OkumaBaslat();
        return ListeIcerik(null, null, null, null, [id]).SingleOrDefault();
    }

    /// <summary>Eski tam liste sözleşmesini değiştirmeden, tarih/kimlik anahtarıyla sınırlı okuma.
    /// Kanal süzgeci alış/ekstre dağılımından sonra uygulanır; bu yüzden önce SQL'den küçük aday grupları alınır,
    /// her grup çözümlendikten sonra sayfaya eklenir. Yeni kayıtlar önce gelir; eski tam liste sırası değişmez.</summary>
    public IslemSayfasi Sayfala(DateOnly? baslangic, DateOnly? bitis, string? kanal, string? cari,
        (DateOnly Tarih, int Id)? imlec, int limit, CancellationToken ct = default, string? giderTuru = null)
    {
        ct.ThrowIfCancellationRequested();
        using var snapshot = _db.OkumaBaslat();
        var query = TureGore(_db.Islemler.AsNoTracking(), giderTuru);
        if (baslangic is { } ilk)
            query = query.Where(i => i.Tarih >= ilk);
        if (bitis is { } son)
            query = query.Where(i => i.Tarih <= son);
        if (!string.IsNullOrWhiteSpace(cari))
            query = query.Where(i => i.Cari.Contains(cari));
        if (imlec is { } onceki)
            query = query.Where(i => i.Tarih < onceki.Tarih || i.Tarih == onceki.Tarih && i.Id < onceki.Id);

        var bulunan = new List<IslemOkuDto>(limit + 1);
        while (bulunan.Count <= limit)
        {
            ct.ThrowIfCancellationRequested();
            var adaylar = query.OrderByDescending(i => i.Tarih).ThenByDescending(i => i.Id).Take(TaramaGrubu)
                .Select(i => new { i.Id, i.Tarih }).ToList();
            if (adaylar.Count == 0)
                break;
            bulunan.AddRange(ListeIcerik(null, null, kanal, null, adaylar.Select(i => i.Id).ToArray()).Reverse());
            ct.ThrowIfCancellationRequested();
            var sonAday = adaylar[^1];
            query = query.Where(i => i.Tarih < sonAday.Tarih || i.Tarih == sonAday.Tarih && i.Id < sonAday.Id);
        }
        var devamVar = bulunan.Count > limit;
        if (devamVar)
            bulunan.RemoveRange(limit, bulunan.Count - limit);
        return new(bulunan, devamVar ? $"{bulunan[^1].Tarih:yyyyMMdd}-{bulunan[^1].Id}" : null, devamVar);
    }

    public static (DateOnly Tarih, int Id)? ImleciOku(string imlec)
    {
        var parcalar = imlec.Split('-');
        return parcalar.Length == 2 && DateOnly.TryParseExact(parcalar[0], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var tarih)
            && int.TryParse(parcalar[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
            && id > 0 ? (tarih, id) : null;
    }

    private IReadOnlyList<IslemOkuDto> ListeIcerik(DateOnly? baslangic, DateOnly? bitis, string? kanal, string? cari,
        IReadOnlyCollection<int>? sinirliIdler, string? giderTuru = null)
    {
        var query = TureGore(_db.Islemler.AsNoTracking(), giderTuru);
        if (sinirliIdler is not null)
            query = query.Where(i => sinirliIdler.Contains(i.Id));
        if (baslangic is { } ilk)
            query = query.Where(i => i.Tarih >= ilk);
        if (bitis is { } son)
            query = query.Where(i => i.Tarih <= son);
        if (!string.IsNullOrWhiteSpace(cari))
            query = query.Where(i => i.Cari.Contains(cari));
        var kayitlar = query.OrderBy(i => i.Tarih).ThenBy(i => i.Id).ToList();
        var secilenIdler = query.Select(i => i.Id);
        var monthly = _db.AylikGiderOdemeler.AsNoTracking().Where(p => !p.Iptal && p.IslemId != null && secilenIdler.Contains(p.IslemId.Value)).ToDictionary(p => p.IslemId!.Value);
        // Yalnız listedeki aylık gider ödemelerinin revizyonları okunur (bütün şablon geçmişi değil).
        var revizyonIdleri = monthly.Values.Select(p => p.RevizyonId).Distinct().ToList();
        var revisions = _db.AylikGiderRevizyonlar.AsNoTracking().Where(r => revizyonIdleri.Contains(r.Id)).ToDictionary(r => r.Id);
        var imports = _db.EkstreKayitlar.AsNoTracking().Where(k => !k.Iptal && k.IslemId != null && secilenIdler.Contains(k.IslemId.Value)).ToDictionary(k => k.IslemId!.Value);
        // Kanal adları bir kez: aylık gider ve ekstre satırı başına Kanallar sorgusu atılmaz.
        var kanalAdlari = _db.Kanallar.AsNoTracking().ToDictionary(k => k.Id, k => k.Ad);

        // Filtre dışındaki eski ödemeler de kümülatif kuruş hesabına katılır.
        var alislar = _db.Alislar.AsNoTracking()
            .Where(a => a.Odemeler.Any(o => secilenIdler.Contains(o.IslemId)))
            .Include(a => a.Kalemler).ThenInclude(k => k.Dagilimlar).ThenInclude(d => d.KanalKaydi)
            .Include(a => a.Odemeler).ThenInclude(o => o.Islem)
            .AsSplitQuery().ToList();

        var eslemeler = new Dictionary<int, Esleme>();
        foreach (var alis in alislar)
        {
            bool bekliyor = alis.Durum != AlisDurumlari.Onaylandi;
            var dagilimlar = AlisHesaplari.OdemeDagilimlari(alis);
            var adlar = alis.Kalemler.SelectMany(k => k.Dagilimlar)
                .GroupBy(d => d.KanalId).ToDictionary(g => g.Key, g => g.First().KanalKaydi.Ad);
            foreach (var odeme in alis.Odemeler)
            {
                if (bekliyor)
                {
                    eslemeler.Add(odeme.IslemId, new Esleme(alis.Id, true, null, [KanalEtiketleri.DagilimBekliyor]));
                    continue;
                }
                var paylar = dagilimlar[odeme.IslemId].Where(p => p.Tutar > 0).OrderBy(p => p.KanalId).ToArray();
                eslemeler.Add(odeme.IslemId, new Esleme(alis.Id, false,
                    paylar.Length == 1 ? paylar[0].KanalId : null,
                    paylar.Select(p => adlar[p.KanalId]).ToArray()));
            }
        }

        var sonuc = new List<IslemOkuDto>();
        foreach (var kayit in kayitlar)
        {
            if (imports.TryGetValue(kayit.Id, out var imported))
            {
                var shares = FinansTakipServisi.Adlandir(kanalAdlari, FinansTakipServisi.Read<TakipKanalPayi>(imported.DagilimJson)
                    .Select(p => new KanalPayYaz(p.KanalId!.Value, p.Tutar)));
                if (!string.IsNullOrWhiteSpace(kanal) && !shares.Any(s => s.Kanal == kanal))
                    continue;
                sonuc.Add(new(kayit.Id, kayit.Tarih, kayit.Cari, kayit.TutarTl, shares.Count == 0 ? KanalEtiketleri.GenelKasa : string.Join(" / ", shares.Select(s => s.Kanal)),
                    shares.Count == 1 ? shares[0].KanalId : null, kayit.Tip, kayit.Not, null, EkstreKayitId: imported.Id, Surum: kayit.Surum, GiderTuru: kayit.GiderTuru));
                continue;
            }
            if (monthly.TryGetValue(kayit.Id, out var monthlyPayment))
            {
                var revision = revisions[monthlyPayment.RevizyonId];
                var shares = FinansTakipServisi.Adlandir(kanalAdlari, FinansTakipServisi.Read<KanalPayYaz>(revision.DagilimJson));
                if (!string.IsNullOrWhiteSpace(kanal) && !shares.Any(s => s.Kanal == kanal))
                    continue;
                sonuc.Add(new(kayit.Id, kayit.Tarih, kayit.Cari, kayit.TutarTl, shares.Count == 0 ? KanalEtiketleri.GenelKasa : string.Join(" / ", shares.Select(s => s.Kanal)),
                    shares.Count == 1 ? shares[0].KanalId : null, kayit.Tip, kayit.Not, null, AylikGiderOdemeId: monthlyPayment.Id, Surum: kayit.Surum, GiderTuru: kayit.GiderTuru));
                continue;
            }
            eslemeler.TryGetValue(kayit.Id, out var esleme);
            var adlar = esleme?.KanalAdlari ?? [kayit.Kanal];
            if (!string.IsNullOrWhiteSpace(kanal) && !adlar.Contains(kanal, StringComparer.Ordinal))
                continue;
            sonuc.Add(new IslemOkuDto(kayit.Id, kayit.Tarih, kayit.Cari, kayit.TutarTl,
                string.Join(" / ", adlar), esleme is null ? kayit.KanalId : esleme.KanalId,
                kayit.Tip, kayit.Not, kayit.KrediKartiId, esleme?.AlisId, esleme?.Bekliyor ?? false, Surum: kayit.Surum, GiderTuru: kayit.GiderTuru));
        }

        // ERP12'de eşleşen carinin adı (docs/specs/2026-11-25-erp12-aktarimi.md); kaydın kendisi değişmez.
        var cariler = sonuc.Count == 0 ? [] : ErpEslestirme.Cariler(_db, EslesmeTurleri.Gider);
        return cariler.Count == 0 ? sonuc : sonuc.Select(r => cariler.TryGetValue(r.Id, out var ad) ? r with { ErpCari = ad } : r).ToList();
    }

    private sealed record Esleme(int AlisId, bool Bekliyor, int? KanalId, string[] KanalAdlari);
}
