using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Alıcı hesapları (Ayarlar > Kullanıcılar; eskiden Alışlar sayfasındaydı, davranış aynı): yalnız editör okur ve yazar,
/// şifre boşsa korunur, pasife alınabilir, oturum değişince liste ve form kalkar. Silme: <see cref="AliciSilmeTests"/>.</summary>
public class AliciHesaplariViewModelTests
{
    private static AliciHesaplariViewModel Vm(AlislarViewModelTests.SahteAlisApi api, AuthViewModel? auth = null) => new(api, auth ?? TestOturumu.Ac());

    [Fact]
    public async Task Editor_yukleyince_hesaplar_listelenir()
    {
        var api = new AlislarViewModelTests.SahteAlisApi { AliciListe = [new(1, "ali", "Ali", true), new(2, "veli", "Veli", false)] };
        var vm = Vm(api);
        await vm.YukleAsync();
        Assert.Equal(new[] { 1, 2 }, vm.Alicilar.Select(a => a.Id));
        Assert.True(vm.VeriHazir);
        Assert.Null(vm.Hata);
    }

    [Theory]
    [InlineData(Rol.Alici)]
    [InlineData(Rol.Izleyici)]
    public async Task Izleyici_ve_alici_hesaplari_okuyamaz(Rol rol)
    {
        var api = new AlislarViewModelTests.SahteAlisApi { AliciListe = [new(1, "ali", "Ali", true)] };
        var vm = Vm(api, TestOturumu.Ac(rol));
        await vm.YukleAsync();
        Assert.Equal(0, api.HesapOkuma);
        Assert.Empty(vm.Alicilar);
    }

    [Fact]
    public async Task Yukleme_hatasi_son_listeyi_silmez_ve_hata_yazar()
    {
        var api = new AlislarViewModelTests.SahteAlisApi { AliciListe = [new(1, "ali", "Ali", true)] };
        var vm = Vm(api);
        await vm.YukleAsync();
        api.AliciOkumaHatasi = new HttpRequestException();
        await vm.YukleAsync();
        Assert.Single(vm.Alicilar);
        Assert.True(vm.VeriEski);
        Assert.NotNull(vm.Hata);
    }

    [Fact]
    public async Task Alici_hesabi_sifreyi_bos_birakinca_korur_pasife_alinabilir()
    {
        var api = new AlislarViewModelTests.SahteAlisApi();
        var vm = Vm(api);
        await vm.YukleAsync();
        vm.AliciDuzenleCommand.Execute(new AliciDto(4, "ayse", "Ayşe", true));
        vm.AliciAktif = false;
        await vm.AliciKaydetCommand.ExecuteAsync(null);
        Assert.False(api.SonAlici!.Aktif);
        Assert.Null(api.SonAlici.Sifre);
        Assert.Equal("", vm.AliciSifre);
        Assert.Equal("Alıcı hesabı kaydedildi. Pasifleştirme veya şifre değişimi eski oturumu kapatır.", vm.Mesaj);
    }

    [Fact]
    public async Task Yeni_hesap_icin_ad_kullanici_ve_8_karakterlik_sifre_gerekir()
    {
        var api = new AlislarViewModelTests.SahteAlisApi();
        var vm = Vm(api);
        await vm.AliciKaydetCommand.ExecuteAsync(null);
        Assert.Equal("Alıcının adını ve kullanıcı adını yazın.", vm.Hata);
        vm.AliciAd = "Ayşe";
        vm.AliciKullanici = "ayse";
        vm.AliciSifre = new string('k', 4); // 8 karakterden kısa
        await vm.AliciKaydetCommand.ExecuteAsync(null);
        Assert.Equal("Yeni şifre en az 8 karakter olmalıdır.", vm.Hata);
        Assert.Null(api.SonAlici);
        vm.AliciSifre = new string('u', 10);
        await vm.AliciKaydetCommand.ExecuteAsync(null);
        Assert.Equal("ayse", api.SonAlici!.Kullanici);
        Assert.Contains(vm.Alicilar, a => a.Kullanici == "ayse");
        Assert.Equal(0, vm.AliciId);
    }

    [Fact]
    public async Task Alici_rolu_hesap_kaydedemez()
    {
        var api = new AlislarViewModelTests.SahteAlisApi();
        var vm = Vm(api, TestOturumu.Ac(Rol.Alici));
        vm.AliciAd = "Ayşe";
        vm.AliciKullanici = "ayse";
        vm.AliciSifre = new string('u', 10);
        await vm.AliciKaydetCommand.ExecuteAsync(null);
        Assert.Null(api.SonAlici);
    }

    [Fact]
    public async Task Oturum_degisince_liste_ve_form_kalkar()
    {
        var auth = TestOturumu.Ac();
        var api = new AlislarViewModelTests.SahteAlisApi { AliciListe = [new(1, "ali", "Ali", true)] };
        var vm = Vm(api, auth);
        await vm.YukleAsync();
        vm.AliciDuzenleCommand.Execute(vm.Alicilar[0]);
        Assert.Equal(1, vm.AliciId);
        TestOturumu.YeniOturum(auth, Rol.Editor);
        Assert.Empty(vm.Alicilar);
        Assert.Equal(0, vm.AliciId);
        Assert.Equal("", vm.AliciKullanici);
        Assert.False(vm.VeriHazir);
    }
}
