using System.Globalization;

namespace Kasa.App.Core;

/// <summary>tr-TR para, tarih aralığı ve dosya boyutu biçimleri.</summary>
public static class Bicim
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static string Tl(decimal n) => n.ToString("#,##0.00", Tr);

    /// <summary>Tek başına duran tutar: "1.234,56 ₺". Tutar ile simge arasında bölünmez boşluk (U+00A0) olur; dar kutuda ₺ tek başına
    /// alt satıra düşmez (KR-05). Başlıklı tablolardaki tutarlar işaretsiz <see cref="Tl"/> kalır; bildirimler sunucuda "TL" yazar.</summary>
    public static string TlSimgeli(decimal n) => Tl(n) + "\u00A0₺";

    /// <summary>Oranı yüzde olarak yazar (0,0185 → "1,85"; "%" eki çağıranın): en çok iki ondalık, gereksiz sıfır yok.</summary>
    public static string Yuzde(decimal oran) => (oran * 100).ToString("0.##", Tr);

    /// <summary>Hiç başarılı yükleme yokken son güncelleme satırı (iki sayfa ailesinde aynı; tasarım 2026-10-02 §3).</summary>
    public const string HenuzYuklenmedi = "Henüz yüklenmedi.";

    /// <summary>Son yükleme hata verdi, gösterilen veri son başarılı yüklemeden: son güncelleme satırının eki.</summary>
    public const string EskiVeriEki = " · güncel olmayabilir";

    /// <summary>Son güncelleme satırı (bütün sayfalarda tek biçim, ekran denemesi G-3): "Son güncelleme: 03.10.2026 18:12", veri
    /// eskiyse <see cref="EskiVeriEki"/> ekiyle; zaman yoksa <see cref="HenuzYuklenmedi"/>.</summary>
    public static string SonGuncelleme(DateTimeOffset? zaman, bool eski) => zaman is { } z
        ? $"Son güncelleme: {z:dd.MM.yyyy HH:mm}" + (eski ? EskiVeriEki : "")
        : HenuzYuklenmedi;

    public static string ImzaliTl(decimal n) => (n < 0 ? "-" : "+") + Tl(Math.Abs(n));

    /// <summary>Dönem seçici etiketi: "13 Tem – 19 Tem"; yıllı "13 Tem 2026 – 19 Tem 2026" (gelir formu dönem
    /// toplamını yerine koyduğundan farklı yılların aynı haftaları karışmasın).</summary>
    public static string Donem(Kasa.ApiClient.DonemDto d, bool yilli = false) => Aralik(d.Start, d.End, yilli);

    /// <summary>Tarih aralığı etiketi; dönem seçicisiyle aynı biçim ("06 Tem – 12 Tem").</summary>
    public static string Aralik(DateOnly bas, DateOnly bit, bool yilli = false)
    {
        var bicim = yilli ? "dd MMM yyyy" : "dd MMM";
        return $"{bas.ToString(bicim, Tr)} – {bit.ToString(bicim, Tr)}";
    }

    /// <summary>Dosya boyutu: "512 B", "12,3 KB", "150 MB".</summary>
    /// <summary>Gigabayt, bir ondalık (ör. "12,5 GB"); disk alanı ve yedek boyutu gösterimi.</summary>
    public static string Gb(long bayt) => (bayt / (1024d * 1024 * 1024)).ToString("0.0", Tr) + " GB";

    public static string Boyut(long bayt) => bayt switch
    {
        < 1024 => $"{bayt} B",
        < 1024 * 1024 => (bayt / 1024d).ToString("0.#", Tr) + " KB",
        _ => (bayt / (1024d * 1024)).ToString("0.#", Tr) + " MB",
    };
}
