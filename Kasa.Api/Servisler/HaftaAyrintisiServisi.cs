using Kasa.Api.Data;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api.Servisler;

/// <summary>
/// Haftanın ayrıntısı (docs/specs/2026-12-03-haftanin-ayrintisi.md; <c>GET /api/rapor/hafta</c>): verilen günü içeren dönemin kanal özeti,
/// ödenenleri, ödenecekleri ve (içinde bulunulan haftada) tahmini sonu. Dönem <see cref="DonemUretici"/>'nin dönemidir (pazartesi–pazar, ay
/// sonunda kesilir); takip başlangıcı hafta ortasındaysa ilk dönem, haftalık rapordaki gibi, başlangıçta açılır. İkinci bir hesap kuralı yoktur:
/// özet ve ödenenler Kasa kontrolü dökümüyle aynı bugünle sınırlı tek yükten gelir (<see cref="HesapServisi.DokumVeHaftalik"/>). Özet o dönemin
/// haftalık satırıdır (içinde bulunulan haftada bugüne kadar). Ödenenler dönemin gider döküm satırlarıdır (<see cref="HesapMotoru.KasaHareketleri"/>;
/// iade ve eksi satırlar dahil): aynı kaynağın kanal payları tek satırda, kanal tutarı kanal devrine etkinin, toplam genel kasaya etkinin tersi,
/// kanal dışı ikisinin farkıdır. Böylece her kanalın ödenen sütunu dönemin Giden'ine, kanal + kanal dışı toplamı ToplamGiden'e birebir eşittir.
/// Bugünden sonraya tarihli kayıt kasadan henüz çıkmamıştır: ne özete ne ödenenlere girer, ödenecektir. Ödenecekler ve tahmin
/// HaftaAyrintisiServisi.Odenecekler.cs'tedir. Gelecek haftada özet yoktur, ödenenler boştur; geçmiş haftada ödenecek ve tahmin yoktur.
/// </summary>
public sealed partial class HaftaAyrintisiServisi(KasaDbContext db, HesapServisi hesap)
{
    /// <summary>Bugünden en çok kaç gün sonrası sorulabilir (8 hafta, sınır dahil).</summary>
    public const int EnCokIleriGun = 56;
    public const string IleriSiniriIletisi = "En çok 8 hafta ileriye bakılabilir.";
    public const string BaslangicOncesiIletisi = "Tarih takip başlangıcından önce olamaz.";

    /// <summary>Sorulan günün doğrulaması: en erken takip başlangıcı, en geç bugün + <see cref="EnCokIleriGun"/>. Geçerliyse null, değilse
    /// alan bazlı 400 (<c>errors["tarih"]</c>).</summary>
    public IResult? Dogrula(DateOnly tarih)
    {
        var v = new GirdiDogrulama();
        v.Kontrol(tarih >= TakipBaslangici(), "tarih", BaslangicOncesiIletisi);
        v.Kontrol(tarih <= db.Bugunu().AddDays(EnCokIleriGun), "tarih", IleriSiniriIletisi);
        return v.Sonuc();
    }

    /// <summary>Günü içeren dönemin ayrıntısı; tek okuma anlık görüntüsünde. Gün takip başlangıcından önceyse
    /// <see cref="ArgumentOutOfRangeException"/> (uç önce <see cref="Dogrula"/>'yı çağırır).</summary>
    public HaftaAyrintisiDto Hafta(DateOnly tarih, CancellationToken ct)
    {
        using var okuma = db.OkumaBaslat();
        var takip = new TakipHesapBaglami(db, ct);
        var bugun = takip.Bugun;
        var baslangic = TakipBaslangici();
        ArgumentOutOfRangeException.ThrowIfLessThan(tarih, baslangic);
        var ayBasi = new DateOnly(tarih.Year, tarih.Month, 1);
        var aySonu = new DateOnly(tarih.Year, tarih.Month, DateTime.DaysInMonth(tarih.Year, tarih.Month));
        var donem = DonemUretici.Uret(ayBasi > baslangic ? ayBasi : baslangic, aySonu).Single(d => d.Icerir(tarih));
        var durum = donem.End < bugun ? HaftaDurumlari.Gecmis : donem.Start > bugun ? HaftaDurumlari.Gelecek : HaftaDurumlari.BuHafta;
        // Geçmiş haftada ödenecek gösterilmez: o haftanın kalemi ya ödendi ya da bugünün haftasında gecikmiş görünür.
        var (odenecekler, uyari) = durum == HaftaDurumlari.Gecmis ? ([], null) : Odenecekler(takip, donem, baslangic, durum == HaftaDurumlari.BuHafta);
        if (durum == HaftaDurumlari.Gelecek)
        {
            // Raporun kanal sırası: HesapServisi'nin yüklemesiyle aynı sorgu.
            var gelecekKanallari = db.Kanallar.AsNoTracking().OrderBy(k => k.Sira).ToList()
                .Where(k => k.Aktif || Payi(odenecekler, k.Ad)).Select(k => k.Ad).ToList();
            return Yanit(donem, durum, gelecekKanallari, null, [], odenecekler, uyari);
        }

        var (dokum, haftalik) = hesap.DokumVeHaftalik(takip);
        // Bugünün döneminde raporun son dönemi bugünde kesilir; başlangıcı aynıdır.
        var satir = haftalik.Single(h => h.Donem.Start == donem.Start);
        var giderler = dokum.Hareketler.Where(h => h.Islem is not null && donem.Icerir(h.EtkiTarihi) && h.EtkiTarihi <= bugun).ToList();
        var odenenler = Odenenler(dokum, giderler);
        // Pasif kanal o hafta tutarı varsa (ödenen ya da ödenecek payı, özette geleni ya da gideni) sütun olarak kalır: payı kaybolmaz.
        var kanallar = dokum.Kanallar
            .Where(k => k.Aktif || Payi(odenenler, k.Ad) || Payi(odenecekler, k.Ad) || satir.Kanallar.Any(s => s.Kanal == k.Ad && (s.Gelen != 0 || s.Giden != 0)))
            .Select(k => k.Ad).ToList();
        return Yanit(donem, durum, kanallar, new HaftaOzetiDto(satir.Kanallar, satir.ToplamGelen, satir.ToplamGiden, satir.KasaSonucu, satir.KasaDevir),
            odenenler, odenecekler, uyari);
    }

    /// <summary>Yanıt: kalemler yanıtın kanal sütunlarına dökülür; toplamlar sütunlardan, tahmin yalnız içinde bulunulan haftada.
    /// <paramref name="uyari"/>: okunamayan ödenecek kaynaklarının uyarısı.</summary>
    private static HaftaAyrintisiDto Yanit(Donem donem, string durum, IReadOnlyList<string> kanallar, HaftaOzetiDto? ozet,
        IReadOnlyList<HamKalem> odenenler, IReadOnlyList<HamKalem> odenecekler, string? uyari)
    {
        var odenen = odenenler.Select(k => k.Dto(kanallar)).ToList();
        var odenecek = odenecekler.Select(k => k.Dto(kanallar)).ToList();
        return new(donem.Start, donem.End, durum, kanallar, ozet, odenen, odenecek, Toplamlar(kanallar, odenen, odenecek),
            durum == HaftaDurumlari.BuHafta && ozet is not null ? Tahmin(ozet, kanallar, odenecek) : null, uyari);
    }

    /// <summary>Gider döküm satırlarından ödenenler: aynı kaynağın (<see cref="KasaHareketi.KaynakAnahtari"/>) aynı günkü satırları kanal
    /// paylarıdır ve tek satırda birleşir; anahtarsız satır tek başınadır. Sıra: tarih, aynı günde toplam büyükten küçüğe.</summary>
    private static List<HamKalem> Odenenler(KasaDokumu dokum, IReadOnlyList<KasaHareketi> giderler) =>
        giderler.Select((h, sira) => (Hareket: h, Sira: sira))
            .GroupBy(x => (x.Hareket.KaynakAnahtari, x.Hareket.EtkiTarihi, x.Hareket.KartAySonu, Tek: x.Hareket.KaynakAnahtari is null ? x.Sira : -1), x => x.Hareket)
            .Select(g => DokumKalemi(dokum, g.ToList()))
            .OrderBy(s => s.Tarih).ThenByDescending(s => s.Toplam)
            .ToList();

    /// <summary>Bir kaynağın döküm satırları: açıklama, tür ve kendiliğinden işleme dökümün görünümüyle aynı; kanal payı kanal etkisinin, toplam
    /// genel kasa etkisinin tersi; kanal dışı kalan.</summary>
    private static HamKalem DokumKalemi(KasaDokumu dokum, IReadOnlyList<KasaHareketi> paylar)
    {
        var ilk = paylar[0];
        var gorunum = dokum.Dto(ilk);
        return new(ilk.EtkiTarihi, gorunum.Aciklama, gorunum.Tur, ilk.Islem!.GiderTuru, gorunum.Otomatik, Gecikmis: false, Not: null,
            paylar.Where(h => h.KanalEtkisi != 0).GroupBy(h => h.Kanal).ToDictionary(g => g.Key, g => -g.Sum(h => h.KanalEtkisi)),
            -paylar.Sum(h => h.GenelKasaEtkisi));
    }

    /// <summary>Kalemin sütunlara dökülmemiş hâli: gerçek kanalların payları adla (yalnız sıfırdan farklı paylar), toplam ödeme yönünde.
    /// Sütunu olmayan pay kalmaz (sütunlar payı olan her kanalı içerir); kanal dışı = toplam − kanal sütunları.</summary>
    private sealed record HamKalem(DateOnly Tarih, string Aciklama, string Kaynak, string? GiderTuru, bool Otomatik, bool Gecikmis, string? Not,
        IReadOnlyDictionary<string, decimal> Paylar, decimal Toplam)
    {
        public HaftaKalemiDto Dto(IReadOnlyList<string> kanallar)
        {
            var sutunlar = kanallar.Select(k => new HaftaKanalTutari(k, Paylar.GetValueOrDefault(k))).ToList();
            return new(Tarih, Aciklama, Kaynak, GiderTuru, Otomatik, Gecikmis, Not, sutunlar, Toplam - sutunlar.Sum(s => s.Tutar), Toplam);
        }
    }

    /// <summary>Kalemlerden birinde kanalın payı var mı (pasif kanalın sütunu için).</summary>
    private static bool Payi(IEnumerable<HamKalem> kalemler, string kanal) => kalemler.Any(k => k.Paylar.ContainsKey(kanal));

    /// <summary>Ödenen ve ödenecek kanal sütunlarının ve kanal dışının toplamları (yanıtın kanal sırasıyla).</summary>
    private static HaftaToplamlariDto Toplamlar(IReadOnlyList<string> kanallar, IReadOnlyList<HaftaKalemiDto> odenenler, IReadOnlyList<HaftaKalemiDto> odenecekler) =>
        new(Sutunlar(kanallar, odenenler), odenenler.Sum(s => s.KanalDisi), Sutunlar(kanallar, odenecekler), odenecekler.Sum(s => s.KanalDisi));

    private static List<HaftaKanalTutari> Sutunlar(IReadOnlyList<string> kanallar, IReadOnlyList<HaftaKalemiDto> satirlar) =>
        kanallar.Select((k, i) => new HaftaKanalTutari(k, satirlar.Sum(s => s.Kanallar[i].Tutar))).ToList();

    private DateOnly TakipBaslangici() => db.Ayarlar.AsNoTracking().Select(a => a.TakipBaslangic).First();
}
