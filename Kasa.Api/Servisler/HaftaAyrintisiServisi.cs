using Kasa.Api.Data;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api.Servisler;

/// <summary>
/// Haftanın ayrıntısı (docs/specs/2026-12-03-haftanin-ayrintisi.md; <c>GET /api/rapor/hafta</c>): verilen günü içeren dönemin kanal özeti ve
/// ödenenleri. Dönem <see cref="DonemUretici"/>'nin dönemidir (pazartesi–pazar, ay sonunda kesilir); takip başlangıcı hafta ortasındaysa ilk
/// dönem, haftalık rapordaki gibi, başlangıçta açılır. İkinci bir hesap kuralı yoktur: özet ve ödenenler Kasa kontrolü dökümüyle aynı bugünle
/// sınırlı tek yükten gelir (<see cref="HesapServisi.DokumVeHaftalik"/>). Özet o dönemin haftalık satırıdır (içinde bulunulan haftada bugüne
/// kadar). Ödenenler dönemin gider döküm satırlarıdır (<see cref="HesapMotoru.KasaHareketleri"/>; iade ve eksi satırlar dahil): aynı kaynağın
/// kanal payları tek satırda, kanal tutarı kanal devrine etkinin, toplam genel kasaya etkinin tersi, kanal dışı ikisinin farkıdır. Böylece her
/// kanalın ödenen sütunu dönemin Giden'ine, kanal + kanal dışı toplamı ToplamGiden'e birebir eşittir. Bugünden sonraya tarihli kayıt kasadan
/// henüz çıkmamıştır: ne özete ne ödenenlere girer. Gelecek haftada özet yoktur, ödenenler boştur.
/// </summary>
public sealed class HaftaAyrintisiServisi(KasaDbContext db, HesapServisi hesap)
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
        if (durum == HaftaDurumlari.Gelecek)
        {
            // Raporun kanal sırası: HesapServisi'nin yüklemesiyle aynı sorgu.
            var aktifler = db.Kanallar.AsNoTracking().OrderBy(k => k.Sira).ToList().Where(k => k.Aktif).Select(k => k.Ad).ToList();
            return new(donem.Start, donem.End, durum, aktifler, null, [], [], Toplamlar(aktifler, []), null);
        }

        var (dokum, haftalik) = hesap.DokumVeHaftalik(takip);
        // Bugünün döneminde raporun son dönemi bugünde kesilir; başlangıcı aynıdır.
        var satir = haftalik.Single(h => h.Donem.Start == donem.Start);
        var giderler = dokum.Hareketler.Where(h => h.Islem is not null && donem.Icerir(h.EtkiTarihi) && h.EtkiTarihi <= bugun).ToList();
        // Pasif kanal o hafta tutarı varsa (ödenen payı ya da özette geleni/gideni) sütun olarak kalır: payı kaybolmaz.
        var kanallar = dokum.Kanallar
            .Where(k => k.Aktif || giderler.Any(h => h.Kanal == k.Ad && h.KanalEtkisi != 0) || satir.Kanallar.Any(s => s.Kanal == k.Ad && (s.Gelen != 0 || s.Giden != 0)))
            .Select(k => k.Ad).ToList();
        var odenenler = Odenenler(dokum, giderler, kanallar);
        return new(donem.Start, donem.End, durum, kanallar,
            new HaftaOzetiDto(satir.Kanallar, satir.ToplamGelen, satir.ToplamGiden, satir.KasaSonucu, satir.KasaDevir),
            odenenler, [], Toplamlar(kanallar, odenenler), null);
    }

    /// <summary>Gider döküm satırlarından ödenenler: aynı kaynağın (<see cref="KasaHareketi.KaynakAnahtari"/>) aynı günkü satırları kanal
    /// paylarıdır ve tek satırda birleşir; anahtarsız satır tek başınadır. Sıra: tarih, aynı günde toplam büyükten küçüğe.</summary>
    private static List<HaftaKalemiDto> Odenenler(KasaDokumu dokum, IReadOnlyList<KasaHareketi> giderler, IReadOnlyList<string> kanallar) =>
        giderler.Select((h, sira) => (Hareket: h, Sira: sira))
            .GroupBy(x => (x.Hareket.KaynakAnahtari, x.Hareket.EtkiTarihi, x.Hareket.KartAySonu, Tek: x.Hareket.KaynakAnahtari is null ? x.Sira : -1), x => x.Hareket)
            .Select(g => Kalem(dokum, g.ToList(), kanallar))
            .OrderBy(s => s.Tarih).ThenByDescending(s => s.Toplam)
            .ToList();

    /// <summary>Bir kaynağın satırları: açıklama, tür ve kendiliğinden işleme dökümün görünümüyle aynı; kanal tutarı kanal etkisinin, toplam
    /// genel kasa etkisinin tersi; kanal dışı kalan.</summary>
    private static HaftaKalemiDto Kalem(KasaDokumu dokum, IReadOnlyList<KasaHareketi> paylar, IReadOnlyList<string> kanallar)
    {
        var ilk = paylar[0];
        var gorunum = dokum.Dto(ilk);
        var sutunlar = kanallar.Select(k => new HaftaKanalTutari(k, -paylar.Where(h => h.Kanal == k).Sum(h => h.KanalEtkisi))).ToList();
        var toplam = -paylar.Sum(h => h.GenelKasaEtkisi);
        return new(ilk.EtkiTarihi, gorunum.Aciklama, gorunum.Tur, ilk.Islem!.GiderTuru, gorunum.Otomatik, Gecikmis: false, Not: null,
            sutunlar, toplam - sutunlar.Sum(s => s.Tutar), toplam);
    }

    /// <summary>Kanal sütunlarının ve kanal dışının toplamları (yanıtın kanal sırasıyla). Ödenecekler henüz hesaplanmaz: ödenecek kısmı sıfır.</summary>
    private static HaftaToplamlariDto Toplamlar(IReadOnlyList<string> kanallar, IReadOnlyList<HaftaKalemiDto> odenenler) => new(
        kanallar.Select((k, i) => new HaftaKanalTutari(k, odenenler.Sum(s => s.Kanallar[i].Tutar))).ToList(), odenenler.Sum(s => s.KanalDisi),
        kanallar.Select(k => new HaftaKanalTutari(k, 0m)).ToList(), 0m);

    private DateOnly TakipBaslangici() => db.Ayarlar.AsNoTracking().Select(a => a.TakipBaslangic).First();
}
