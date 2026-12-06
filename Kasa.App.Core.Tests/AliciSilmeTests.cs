using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Alışlar'da alıcı hesabı silme: hesap gerekçeyle silinir, listeden kalkar, düzenlenen form boşalır; gerekçesiz istek gitmez;
/// sunucu reddederse hesap kalır ve yeniden deneme aynı istek kimliğini kullanır; izleyici ve alıcı hesap silemez.</summary>
public class AliciSilmeTests
{
    private static async Task<(AlislarViewModel Vm, AlislarViewModelTests.SahteAlisApi Api)> Kur(Rol rol = Rol.Editor)
    {
        var api = new AlislarViewModelTests.SahteAlisApi { AliciListe = [new(1, "ali", "Ali", true), new(2, "veli", "Veli", false)] };
        var vm = new AlislarViewModel(api, new SahteApi(), TestOturumu.Ac(rol));
        await vm.YukleAsync();
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: hesap pencere açılmadan yakalanır, onaydan sonra o hesapla silme istenir.</summary>
    private static Task Sil(AlislarViewModel vm, AliciDto alici, string gerekce) =>
        vm.GerekceyleAsync(() => Task.FromResult<string?>(gerekce), (g, o) => vm.AliciSilAsync(alici, g, o), bosGerekceGecerli: true);

    [Fact]
    public async Task Alici_gerekceyle_silinir_listeden_kalkar_duzenlenen_form_bosalir()
    {
        var (vm, api) = await Kur();
        var ali = vm.Alicilar.Single(a => a.Id == 1);
        vm.AliciDuzenleCommand.Execute(ali);
        Assert.Equal(1, vm.AliciId);

        await Sil(vm, ali, " Yanlış hesap ");

        var (id, govde) = Assert.Single(api.AliciSilmeleri);
        Assert.Equal((1, "ali", true, "Yanlış hesap"), (id, govde.Kullanici, govde.Aktif, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.Equal("veli", Assert.Single(vm.Alicilar).Kullanici);
        Assert.Equal(0, vm.AliciId);
        Assert.Equal("", vm.AliciKullanici);
        Assert.Equal("Alıcı hesabı silindi.", vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Gerekcesiz_istek_gitmez()
    {
        var (vm, api) = await Kur();
        await Sil(vm, vm.Alicilar.Single(a => a.Id == 1), "  ");
        Assert.Empty(api.AliciSilmeleri);
        Assert.Equal("Silme nedenini yazın.", vm.Hata);
        Assert.Equal(2, vm.Alicilar.Count);
    }

    [Fact]
    public async Task Sunucu_reddederse_hesap_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        var ali = vm.Alicilar.Single(a => a.Id == 1);
        const string Ileti = "Bu alıcının 3 alışı var; önce alışları Alışlar ekranından silin ya da hesabı pasif bırakın.";
        api.AliciSilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, Ileti);
        await Sil(vm, ali, "Yanlış hesap");
        Assert.Equal(Ileti, vm.Hata);
        Assert.Equal(2, vm.Alicilar.Count);

        api.AliciSilmeHatasi = null;
        await Sil(vm, ali, "Yanlış hesap");
        Assert.Equal(2, api.AliciSilmeleri.Count);
        Assert.Equal(api.AliciSilmeleri[0].Govde.IstekId, api.AliciSilmeleri[1].Govde.IstekId);
        Assert.DoesNotContain(vm.Alicilar, a => a.Id == 1);
        // Başarılı yeniden deneme önceki hatayı temizler ve başarıyı söyler.
        Assert.Null(vm.Hata);
        Assert.Equal("Alıcı hesabı silindi.", vm.Mesaj);
    }

    [Theory]
    [InlineData(Rol.Alici)]
    [InlineData(Rol.Izleyici)]
    public async Task Izleyici_ve_alici_hesap_silemez(Rol rol)
    {
        var (vm, api) = await Kur(rol);
        await Sil(vm, new AliciDto(1, "ali", "Ali", true), "Yanlış hesap");
        Assert.Empty(api.AliciSilmeleri);
        Assert.Equal(2, vm.Alicilar.Count);
        Assert.Null(vm.Hata);
        Assert.Null(vm.Mesaj);
    }
}
