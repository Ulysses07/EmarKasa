using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Alışlar'da alış silme (docs/specs/2026-11-30-alis-silme.md): seçili alış gerekçeyle silinir, listeden kalkar, seçim ve form
/// temizlenir; gerekçesiz istek gitmez; sunucu reddederse alış kalır ve yeniden deneme aynı istek kimliğini kullanır; alıcı silemez;
/// ödemesi olan alışta silme düğmesi yerine ödeme iptali söylenir; gerekçe penceresi açıkken seçim değişirse uyarıda adı geçmeyen alış
/// silinmez.</summary>
public class AlisSilmeTests
{
    private static AlisDto Odemeli() => AlislarViewModelTests.Alis("Onaylandi", 25m) with
    {
        Id = 9,
        Odemeler = [new AlisOdemeDto(1, 90, new(2026, 9, 21), 25m, null, false, [])],
    };

    private static async Task<(AlislarViewModel Vm, AlislarViewModelTests.SahteAlisApi Api)> Kur(Rol rol = Rol.Editor)
    {
        var api = new AlislarViewModelTests.SahteAlisApi { Liste = [AlislarViewModelTests.Alis(), AlislarViewModelTests.Alis() with { Id = 8, Tedarikci = "Doğru tedarikçi" }, Odemeli()] };
        var vm = new AlislarViewModel(api, new SahteApi(), TestOturumu.Ac(rol));
        await vm.YukleAsync();
        await vm.SecCommand.ExecuteAsync(vm.Alislar.Single(a => a.Veri.Id == 7));
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: alış pencere açılmadan yakalanır, onaydan sonra o alışla silme istenir.</summary>
    private static Task Sil(AlislarViewModel vm, string gerekce, Action? pencereAcikken = null)
    {
        var alis = vm.Secili!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.SilAsync(alis, g, o), bosGerekceGecerli: true);
    }

    [Fact]
    public async Task Secili_alis_gerekceyle_silinir_listeden_kalkar_secim_ve_form_temizlenir()
    {
        var (vm, api) = await Kur();
        var alis = vm.Secili!;
        Assert.True(vm.Silinebilir);
        vm.Tedarikci = "Yarım kalmış düzeltme";

        await Sil(vm, " Yanlış tedarikçiye girildi ");

        var (id, govde) = Assert.Single(api.Silmeler);
        Assert.Equal((alis.Id, alis.Surum, "Yanlış tedarikçiye girildi"), (id, govde.Surum, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.DoesNotContain(vm.Alislar, a => a.Veri.Id == alis.Id);
        Assert.Equal(2, vm.Alislar.Count);
        Assert.Null(vm.Secili);
        Assert.Equal("Yeni alış", vm.Baslik);
        Assert.Equal("", vm.Tedarikci);
        Assert.False(vm.KaydedilmemisDegisiklikVar);
        Assert.False(vm.Silinebilir);
        Assert.Equal("Alış silindi.", vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Gerekcesiz_silme_istegi_gitmez()
    {
        var (vm, api) = await Kur();
        await Sil(vm, "  ");
        Assert.Empty(api.Silmeler);
        Assert.Equal("Silme nedenini yazın.", vm.Hata);
        Assert.Equal(7, vm.Secili!.Id);
        Assert.Equal(3, vm.Alislar.Count);
    }

    [Fact]
    public async Task Sunucu_reddederse_alis_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        api.SilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, "2026-08-31 tarihine kadar dönem kilitli.");
        await Sil(vm, "Yanlış giriş");
        Assert.Equal("2026-08-31 tarihine kadar dönem kilitli.", vm.Hata);
        Assert.Equal(3, vm.Alislar.Count);
        Assert.Equal(7, vm.Secili!.Id);

        api.SilmeHatasi = null;
        await Sil(vm, "Yanlış giriş");
        Assert.Equal(2, api.Silmeler.Count);
        Assert.Equal(api.Silmeler[0].Govde.IstekId, api.Silmeler[1].Govde.IstekId);
        Assert.DoesNotContain(vm.Alislar, a => a.Veri.Id == 7);
    }

    [Fact]
    public async Task Gerekce_penceresi_acikken_secim_degisirse_silinmez()
    {
        var (vm, api) = await Kur();
        await Sil(vm, "Yanlış giriş", () => vm.IdIleSec(8));

        Assert.Empty(api.Silmeler);
        Assert.Equal(8, vm.Secili!.Id);
        Assert.Equal(3, vm.Alislar.Count);
        Assert.Equal("Seçili alış değişti. Silmek istediğiniz alışı yeniden açıp tekrar deneyin.", vm.Hata);
    }

    /// <summary>Ödemesi olan alışta silme düğmesi görünmez, yerine ödeme iptali söylenir (alan görünür kalır); ödemesiz alışta düğme
    /// görünür. Seçim yokken alan hiç görünmez.</summary>
    [Fact]
    public async Task Odemeli_alista_silme_dugmesi_yerine_odeme_iptali_soylenir()
    {
        var (vm, _) = await Kur();
        Assert.Equal((true, true), (vm.SilmeAlaniGorunur, vm.Silinebilir));
        vm.IdIleSec(9);
        Assert.Equal((true, false), (vm.SilmeAlaniGorunur, vm.Silinebilir));
        await vm.YeniCommand.ExecuteAsync(null);
        Assert.Equal((false, false), (vm.SilmeAlaniGorunur, vm.Silinebilir));
    }

    [Theory]
    [InlineData(Rol.Alici)]
    [InlineData(Rol.Izleyici)]
    public async Task Editor_olmayan_alisi_silemez(Rol rol)
    {
        var (vm, api) = await Kur(rol);
        Assert.False(vm.SilmeAlaniGorunur);
        Assert.False(vm.Silinebilir);
        await Sil(vm, "Yanlış giriş");
        Assert.Empty(api.Silmeler);
        Assert.Equal(3, vm.Alislar.Count);
    }
}
