using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Ayarlar'da "Hesap güvenliği" (Kullanıcılar) ve "Yedek ve sürüm" ayrı kartlardır (D11): her kart yalnız kendi ileti ve
/// hatasını gösterir. Hesap güvenliği Mesaj/Hata'yı, yedek ve sürüm YedekMesaji/YedekHatasi'nı kullanır.</summary>
public class GuvenlikAlanlariAyriDurumTests
{
    private static GuvenlikViewModel Vm(YeniAkisTests.Sahte api) => new(api, TestOturumu.Ac());

    [Fact]
    public async Task Sifre_degisti_iletisi_yedek_alaninda_gorunmez()
    {
        var vm = Vm(new YeniAkisTests.Sahte());
        vm.MevcutSifre = new string('e', 12);
        vm.YeniSifre = vm.YeniSifreTekrar = "yeni-sifre-1234";
        await vm.SifreDegistirCommand.ExecuteAsync(null);
        Assert.Contains("Şifre değiştirildi", vm.Mesaj);
        Assert.Null(vm.YedekMesaji);
        Assert.Null(vm.YedekHatasi);
    }

    [Fact]
    public async Task Sifre_dogrulama_hatasi_yedek_alaninda_gorunmez()
    {
        var vm = Vm(new YeniAkisTests.Sahte());
        await vm.SifreDegistirCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Hata);
        Assert.Null(vm.YedekHatasi);
    }

    [Fact]
    public async Task Yedek_indirildi_iletisi_sifre_alaninda_gorunmez()
    {
        var vm = Vm(new YeniAkisTests.Sahte());
        await vm.YedekIndirAsync(new MemoryStream());
        Assert.Contains("Yedek indirildi", vm.YedekMesaji);
        Assert.Null(vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Yedek_hatasi_sifre_alaninda_gorunmez()
    {
        var api = new YeniAkisTests.Sahte { YedekYaniti = (_, _) => Task.FromException<IndirmeBilgisi>(new TimeoutException(KasaZamanAsimlari.Ileti)) };
        var vm = Vm(api);
        Assert.Null(await vm.YedekIndirAsync(new MemoryStream()));
        Assert.Contains("zamanında yanıt vermedi", vm.YedekHatasi);
        Assert.Null(vm.Hata);
        Assert.Null(vm.Mesaj);
    }

    [Fact]
    public async Task Yedek_islemi_sifre_iletisini_silmez_sifre_islemi_yedek_iletisini_silmez()
    {
        var vm = Vm(new YeniAkisTests.Sahte());
        await vm.YedekIndirAsync(new MemoryStream());
        vm.MevcutSifre = new string('e', 12);
        vm.YeniSifre = vm.YeniSifreTekrar = "yeni-sifre-1234";
        await vm.SifreDegistirCommand.ExecuteAsync(null);
        Assert.Contains("Yedek indirildi", vm.YedekMesaji);
        Assert.Contains("Şifre değiştirildi", vm.Mesaj);
    }

    [Fact]
    public async Task Yeni_yedek_islemi_onceki_yedek_hatasini_ve_iletisini_temizler()
    {
        var api = new YeniAkisTests.Sahte { YedekYaniti = (_, _) => Task.FromException<IndirmeBilgisi>(new InvalidOperationException("x")) };
        var vm = Vm(api);
        await vm.YedekIndirAsync(new MemoryStream());
        Assert.NotNull(vm.YedekHatasi);
        api.YedekYaniti = null;
        await vm.YedekIndirAsync(new MemoryStream());
        Assert.Null(vm.YedekHatasi);
        Assert.Contains("Yedek indirildi", vm.YedekMesaji);
    }

    [Fact]
    public async Task Oturum_degisince_iki_alanin_iletileri_de_kalkar()
    {
        var auth = TestOturumu.Ac();
        var vm = new GuvenlikViewModel(new YeniAkisTests.Sahte(), auth);
        await vm.YedekIndirAsync(new MemoryStream());
        vm.MevcutSifre = new string('e', 12);
        vm.YeniSifre = vm.YeniSifreTekrar = "yeni-sifre-1234";
        await vm.SifreDegistirCommand.ExecuteAsync(null);
        TestOturumu.YeniOturum(auth, Rol.Editor);
        Assert.Null(vm.Mesaj);
        Assert.Null(vm.Hata);
        Assert.Null(vm.YedekMesaji);
        Assert.Null(vm.YedekHatasi);
    }
}
