using System.Globalization;
using Kasa.ApiClient;
using Kasa.App.Converters;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core.Tests;

/// <summary>
/// Kasa.App dönüştürücüleri (maui-8'in dönüştürücü yarısı, tests-9): XAML bağlamalarındaki biçim ve renk mantığı,
/// uygulamanın kendi kaynak dosyalarıyla (csproj'da bağlı derleme) sınanır. Görünüm tr-TR'dir: bağlamanın verdiği kültür
/// ve iş parçacığı kültürü ne olursa olsun ay adı, baş harf ve para metni Türkçe kurallarla üretilir. maui-8'in sayfa
/// kod-arkası yarısı App.Core'a taşındı ve orada sınanır: belge ekleme (AlislarViewModel.BelgeEkleAsync, DosyaSecimKurallari;
/// YeniAkisTests, DosyaSecimKurallariTests), ekstre PDF seçimi (EkstreAktarmaViewModel.PdfSecVeYukleAsync; EkstreAktarmaTests)
/// ve ay kilidi onayı (AyKilidiViewModel.OnayMetni/IstekHalaGecerli; KasaKontrolVeAylikGiderTests).
/// </summary>
public class DonusturucuTests
{
    /// <summary>ParaRenk renkleri uygulama paletinden (Colors.xaml) okur.</summary>
    public DonusturucuTests() => GorunumOrtami.Kur();

    private static readonly CultureInfo[] BaglamaKulturleri = [CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("en-US"), CultureInfo.GetCultureInfo("tr-TR")];

    /// <summary>İş parçacığı kültürü İngilizceyken çalıştırır: dönüştürücü tr-TR'yi kendisi seçmeli.</summary>
    private static T IngilizceKulturde<T>(Func<T> islem)
    {
        var onceki = CultureInfo.CurrentCulture;
        var oncekiUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            return islem();
        }
        finally { CultureInfo.CurrentCulture = onceki; CultureInfo.CurrentUICulture = oncekiUi; }
    }

    private static object? Cevir(IValueConverter d, object? deger, object? parametre = null, CultureInfo? kultur = null)
        => d.Convert(deger, typeof(object), parametre, kultur ?? CultureInfo.InvariantCulture);

    /// <summary>Hem tek değerli (<see cref="IValueConverter"/>) hem çok değerli (<see cref="IMultiValueConverter"/>, ör.
    /// <see cref="EsitIseConverter"/>) dönüştürücüler kapsanır: ikisi de XAML bağlamalarında kullanılır.</summary>
    [Fact]
    public void Kapsam_her_donusturucu_bu_sinifta_sinanir()
    {
        // Yeni dönüştürücü eklendiğinde (csproj onu kendiliğinden derler) buraya ve aşağıya testi eklenmeli.
        var bilinen = new[] { typeof(AyAdiConverter), typeof(BelgeAciklamasiConverter), typeof(DoluIseConverter), typeof(DonemBicimConverter),
            typeof(EsitIseConverter), typeof(GiderTuruAdiConverter), typeof(ParaBicimConverter), typeof(ParaRenkConverter), typeof(TersIseConverter) };
        var derlenen = typeof(AyAdiConverter).Assembly.GetTypes()
            .Where(t => t.Namespace == "Kasa.App.Converters" && (typeof(IValueConverter).IsAssignableFrom(t) || typeof(IMultiValueConverter).IsAssignableFrom(t)))
            .ToArray();
        Assert.Equal(bilinen.Select(t => t.Name).Order(), derlenen.Select(t => t.Name).Order());
    }

    /// <summary>Düzenlenen satırın vurgusu: satırın Id'si formun DuzenId'sine eşitse (yeni formda DuzenId 0, hiçbir satır eşleşmez).</summary>
    [Fact]
    public void EsitIse_iki_dolu_ve_esit_degerde_true()
    {
        var d = new EsitIseConverter();
        Assert.Equal(true, d.Convert([5, 5], typeof(bool), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, d.Convert([5, 0], typeof(bool), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, d.Convert([null, null], typeof(bool), null, CultureInfo.InvariantCulture));
        Assert.Equal(false, d.Convert([5], typeof(bool), null, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(1, "Ocak")]
    [InlineData(2, "Şubat")]
    [InlineData(3, "Mart")]
    [InlineData(4, "Nisan")]
    [InlineData(5, "Mayıs")]
    [InlineData(6, "Haziran")]
    [InlineData(7, "Temmuz")]
    [InlineData(8, "Ağustos")]
    [InlineData(9, "Eylül")]
    [InlineData(10, "Ekim")]
    [InlineData(11, "Kasım")]
    [InlineData(12, "Aralık")]
    public void AyAdi_her_ay_turkce_ve_bas_harfi_buyuk(int ay, string beklenen)
    {
        foreach (var kultur in BaglamaKulturleri)
            Assert.Equal(beklenen, IngilizceKulturde(() => Cevir(new AyAdiConverter(), ay, kultur: kultur)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    [InlineData(null)]
    public void AyAdi_aralik_disi_ve_bos_deger_bos_metin(int? ay)
        => Assert.Equal("", Cevir(new AyAdiConverter(), ay));

    [Fact]
    public void AyAdi_sayisal_metin_ve_uzun_sayi_kabul_edilir_sayi_olmayan_metin_hata_verir()
    {
        Assert.Equal("Temmuz", Cevir(new AyAdiConverter(), "7"));
        Assert.Equal("Aralık", Cevir(new AyAdiConverter(), 12L));
        // Bağlama yalnız int ay alanlarına yapılır; sayı olmayan metin Convert.ToInt32'den hata olarak çıkar (bugünkü davranış).
        Assert.Throws<FormatException>(() => Cevir(new AyAdiConverter(), "Temmuz"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("\t\n", false)]
    [InlineData("Hata", true)]
    [InlineData(" x ", true)]
    [InlineData(5, false)]
    public void DoluIse_yalniz_bosluk_disi_metinde_true(object? deger, bool beklenen)
        => Assert.Equal(beklenen, Cevir(new DoluIseConverter(), deger));

    /// <summary>İşlem listesinin tür sütunu: ad görünüm modelinin tek listesinden gelir; türü olmayan "Türü belirlenmemiş" yazar; satır dışı değer boş.</summary>
    [Fact]
    public void GiderTuruAdi_satirin_turunu_gorunur_adla_verir()
    {
        var d = new GiderTuruAdiConverter();
        var satir = new IslemDto(1, new DateOnly(2026, 12, 2), "POS", 10m, "Genel", GiderTipi.Cari, null);
        Assert.Equal(GiderTuruSecimi.Belirlenmemis.Ad, Cevir(d, satir));
        Assert.Equal(GiderTuruSecimi.Ad(GiderTurleri.BankaMasrafi), Cevir(d, satir with { GiderTuru = GiderTurleri.BankaMasrafi }));
        Assert.Equal("", Cevir(d, null));
    }

    [Fact]
    public void DonemBicim_yil_parametresiyle_yilli_diger_parametrelerde_yilsiz()
    {
        var donem = new DonemDto(new DateOnly(2025, 12, 29), new DateOnly(2026, 1, 4), 2025, 12);
        foreach (var kultur in BaglamaKulturleri)
        {
            Assert.Equal("29 Ara – 04 Oca", IngilizceKulturde(() => Cevir(new DonemBicimConverter(), donem, kultur: kultur)));
            Assert.Equal("29 Ara 2025 – 04 Oca 2026", IngilizceKulturde(() => Cevir(new DonemBicimConverter(), donem, "yil", kultur)));
            Assert.Equal("29 Ara – 04 Oca", Cevir(new DonemBicimConverter(), donem, "YIL", kultur)); // parametre büyük/küçük harfe duyarlı
        }
        var ayIci = new DonemDto(new DateOnly(2026, 2, 23), new DateOnly(2026, 2, 28), 2026, 2);
        Assert.Equal("23 Şub – 28 Şub", Cevir(new DonemBicimConverter(), ayIci));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("hazır metin", "hazır metin")]
    [InlineData(42, "42")]
    public void DonemBicim_donem_olmayan_deger_metne_cevrilir(object? deger, string beklenen)
        => Assert.Equal(beklenen, Cevir(new DonemBicimConverter(), deger));

    [Theory]
    [InlineData("1308800", "1.308.800,00")]
    [InlineData("-48200", "-48.200,00")]
    [InlineData("0", "0,00")]
    [InlineData("0.005", "0,01")]
    [InlineData("0.004", "0,00")]
    [InlineData("-0.01", "-0,01")]
    [InlineData("1234.5", "1.234,50")]
    [InlineData("999999999999.99", "999.999.999.999,99")]
    public void ParaBicim_decimal_tr_TR_binlik_nokta_kurus_virgul(string tutar, string beklenen)
    {
        var deger = decimal.Parse(tutar, CultureInfo.InvariantCulture);
        foreach (var kultur in BaglamaKulturleri)
            Assert.Equal(beklenen, IngilizceKulturde(() => Cevir(new ParaBicimConverter(), deger, kultur: kultur)));
    }

    /// <summary>Tek başına duran tutar (Kasalar: genel kasa, kanal bakiyeleri) ₺ simgesi alır; simge ile tutar arasında bölünmez boşluk
    /// (U+00A0) olur, satır sonu ikisini ayırmaz. Başlıklı tablolar parametresiz kalır (UX T-05b / KS-05).</summary>
    [Theory]
    [InlineData("1234.56", "1.234,56 ₺")]
    [InlineData("-50", "-50,00 ₺")]
    [InlineData("0", "0,00 ₺")]
    public void ParaBicim_simgeli_parametresi_tutarin_sonuna_bolunmez_bosluk_ve_lira_ekler(string tutar, string beklenen)
    {
        var deger = decimal.Parse(tutar, CultureInfo.InvariantCulture);
        foreach (var kultur in BaglamaKulturleri)
            Assert.Equal(beklenen, IngilizceKulturde(() => Cevir(new ParaBicimConverter(), deger, "Simgeli", kultur)));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(1500, "1500")]
    [InlineData("12,50", "12,50")]
    public void ParaBicim_decimal_olmayan_deger_bicimlenmeden_metne_cevrilir(object? deger, string beklenen)
        => Assert.Equal(beklenen, Cevir(new ParaBicimConverter(), deger)); // Para alanları decimal'dır; int gelirse biçimlenmez.

    private const string Yesil = "#1B7A4E", Kirmizi = "#C13A2E", Gri = "#6C7163";

    /// <summary>Para rengine tek kural (docs/specs/2026-11-26-slop-temizligi.md §4): artı yeşil, eksi kırmızı, sıfır gri (palet anahtarları
    /// Pos, Neg, Sub). "Gider" parametresi tutarı gider sayar: pozitif gider kırmızı, iade (negatif gider) yeşil.</summary>
    [Theory]
    [InlineData("-0.01", null, Kirmizi)]
    [InlineData("-48200", null, Kirmizi)]
    [InlineData("0", null, Gri)]
    [InlineData("0.01", null, Yesil)]
    [InlineData("1308800", null, Yesil)]
    [InlineData("1334.44", "Gider", Kirmizi)]
    [InlineData("-50", "Gider", Yesil)]
    [InlineData("0", "Gider", Gri)]
    public void ParaRenk_arti_yesil_eksi_kirmizi_sifir_gri(string tutar, string? parametre, string beklenen)
    {
        Assert.Equal(beklenen, Renk(decimal.Parse(tutar, CultureInfo.InvariantCulture), parametre));
    }

    private static string Renk(object? deger, object? parametre = null) => Assert.IsType<Color>(Cevir(new ParaRenkConverter(), deger, parametre)).ToHex();

    [Fact]
    public void ParaRenk_bos_ve_decimal_olmayan_sayilar()
    {
        Assert.Equal(Gri, Renk(null));
        Assert.Equal(Kirmizi, Renk(-5));
        Assert.Equal(Kirmizi, Renk(-0.5d));
        Assert.Equal(Yesil, Renk(3L));
        Assert.Throws<FormatException>(() => Cevir(new ParaRenkConverter(), "tutar"));
    }

    /// <summary>"Gider" parametresiyle tutar yönüyle yazılır: gider "−1.334,44", iade "+50,00", sıfır işaretsiz (ekstre penceresiyle aynı eksi).</summary>
    [Theory]
    [InlineData("1334.44", "−1.334,44")]
    [InlineData("-50", "+50,00")]
    [InlineData("0", "0,00")]
    public void ParaBicim_gider_parametresiyle_isaretli_yazar(string tutar, string beklenen)
    {
        var deger = decimal.Parse(tutar, CultureInfo.InvariantCulture);
        foreach (var kultur in BaglamaKulturleri)
            Assert.Equal(beklenen, IngilizceKulturde(() => Cevir(new ParaBicimConverter(), deger, "Gider", kultur)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData(1, true)]
    public void TersIse_bool_tersler_bool_olmayan_false_sayilir(object? deger, bool beklenen)
    {
        Assert.Equal(beklenen, Cevir(new TersIseConverter(), deger));
        Assert.Equal(beklenen, new TersIseConverter().ConvertBack(deger, typeof(bool), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Belge_aciklamasi_yukleyeni_ve_kaldirma_izini_verir_belge_disinda_bos()
    {
        var belge = new BelgeDto(9, 7, null, "fis.pdf", "application/pdf", 4, DateTimeOffset.UtcNow, "alici", "Ayşe");
        Assert.Equal("Yükleyen: Ayşe", Cevir(new BelgeAciklamasiConverter(), belge));
        Assert.Contains("Kaldırıldı: Editör", (string?)Cevir(new BelgeAciklamasiConverter(), belge with { Silindi = true, Silen = "Editör" }));
        Assert.Null(Cevir(new BelgeAciklamasiConverter(), "fis.pdf"));
    }

    [Fact]
    public void Tek_yonlu_donusturuculer_geri_donusumu_reddeder()
    {
        IValueConverter[] tekYonlu = [new AyAdiConverter(), new BelgeAciklamasiConverter(), new DoluIseConverter(), new DonemBicimConverter(),
            new GiderTuruAdiConverter(), new ParaBicimConverter(), new ParaRenkConverter()];
        foreach (var d in tekYonlu)
            Assert.Throws<NotSupportedException>(() => d.ConvertBack("x", typeof(object), null, CultureInfo.InvariantCulture));
    }
}
