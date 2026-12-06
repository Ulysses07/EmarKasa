namespace Kasa.App.Core.Tests;

/// <summary>Ayarlar sayfasının bir bölümüne gezinme isteği (Alışlar'daki "Alıcı hesapları →": //ayarlar?Bolum=kullanicilar). İstek
/// bir kez tüketilir; geçersiz ya da eksik değer yok sayılır; sayfa görünüyorsa hemen uygulanması istenir.</summary>
public class AyarlarBolumIstegiTests
{
    private static Dictionary<string, object> Sorgu(object deger) => new() { [AyarlarBolumIstegi.Anahtar] = deger };

    [Theory]
    [InlineData(AyarlarBolumu.Genel, "//ayarlar?Bolum=genel")]
    [InlineData(AyarlarBolumu.Kanallar, "//ayarlar?Bolum=kanallar")]
    [InlineData(AyarlarBolumu.Kullanicilar, "//ayarlar?Bolum=kullanicilar")]
    [InlineData(AyarlarBolumu.YedekVeSurum, "//ayarlar?Bolum=yedekvesurum")]
    public void Rota_bolumu_sorguya_yazar_ve_sorgudan_geri_okunur(AyarlarBolumu bolum, string rota)
    {
        Assert.Equal(rota, AyarlarBolumIstegi.Rota(bolum));
        var istek = new AyarlarBolumIstegi();
        istek.Iste(Sorgu(rota[(rota.IndexOf('=') + 1)..]));
        Assert.Equal(bolum, istek.Bekleyen);
    }

    [Fact]
    public void Sayfa_gorunuyorsa_hemen_uygulanmasi_istenir_degilse_sonraki_gorunuse_kalir()
    {
        var istek = new AyarlarBolumIstegi();
        Assert.False(istek.Iste(Sorgu("kullanicilar")));
        Assert.Equal(AyarlarBolumu.Kullanicilar, istek.Bekleyen);
        istek.Gorunuyor = true;
        Assert.True(istek.Iste(Sorgu("kanallar")));
        Assert.Equal(AyarlarBolumu.Kanallar, istek.Bekleyen);
    }

    [Theory]
    [InlineData("")]
    [InlineData("yok")]
    [InlineData("7")]
    public void Gecersiz_deger_yok_sayilir(string deger)
    {
        var istek = new AyarlarBolumIstegi { Gorunuyor = true };
        Assert.False(istek.Iste(Sorgu(deger)));
        Assert.False(istek.Iste(new Dictionary<string, object> { ["BaskaAnahtar"] = "kullanicilar" }));
        Assert.Null(istek.Bekleyen);
    }

    [Fact]
    public void Istek_bir_kez_tuketilir()
    {
        var istek = new AyarlarBolumIstegi();
        istek.Iste(Sorgu("kullanicilar"));
        Assert.Equal(AyarlarBolumu.Kullanicilar, istek.Tuket());
        Assert.Null(istek.Bekleyen);
        Assert.Null(istek.Tuket());
    }

    [Fact]
    public void Bos_sorgu_onceki_bekleyen_istegi_silmez()
    {
        var istek = new AyarlarBolumIstegi();
        istek.Iste(Sorgu("kanallar"));
        istek.Iste(new Dictionary<string, object>());
        Assert.Equal(AyarlarBolumu.Kanallar, istek.Bekleyen);
    }
}
