using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Krediler'de kredi silme (docs/specs/2026-11-30-kredi-silme.md): seçili kredi gerekçeyle silinir, listeden kalkar, seçim
/// temizlenir; gerekçesiz istek gitmez; sunucu reddederse kredi kalır ve yeniden deneme aynı istek kimliğini kullanır; izleyici silemez.</summary>
public class KrediSilmeTests
{
    private static async Task<(KrediTakipViewModel Vm, FinansTakipTests.Sahte Api)> Kur(Rol rol = Rol.Editor)
    {
        var api = new FinansTakipTests.Sahte();
        var finans = new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] };
        var vm = new KrediTakipViewModel(api, finans, new AuthViewModel(new SahteApi()) { AktifRol = rol });
        await vm.YukleAsync();
        await vm.SecCommand.ExecuteAsync(vm.Krediler[0]);
        return (vm, api);
    }

    private static Task Sil(KrediTakipViewModel vm, string gerekce) => vm.GerekceyleAsync(() => Task.FromResult<string?>(gerekce), vm.SilAsync);

    [Fact]
    public async Task Secili_kredi_gerekceyle_silinir_listeden_kalkar_secim_temizlenir()
    {
        var (vm, api) = await Kur();
        var kredi = vm.Secili!;

        await Sil(vm, " Yanlış tutarla girildi ");

        var (id, govde) = Assert.Single(api.Silmeler);
        Assert.Equal((kredi.Id, kredi.Surum, "Yanlış tutarla girildi"), (id, govde.Surum, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.Empty(vm.Krediler);
        Assert.Null(vm.Secili);
        Assert.False(vm.YeniKredi);
        Assert.Equal("Kredi silindi; kasaya etkisi kalktı.", vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Gerekcesiz_silme_istegi_gitmez()
    {
        var (vm, api) = await Kur();
        await vm.GerekceyleAsync(() => Task.FromResult<string?>("  "), vm.SilAsync, bosGerekceGecerli: true);
        Assert.Empty(api.Silmeler);
        Assert.Equal("Silme nedenini yazın.", vm.Hata);
        Assert.Single(vm.Krediler);
    }

    [Fact]
    public async Task Sunucu_reddederse_kredi_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        api.SilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, "2026-08-31 tarihine kadar dönem kilitli.");
        await Sil(vm, "Yanlış giriş");
        Assert.Equal("2026-08-31 tarihine kadar dönem kilitli.", vm.Hata);
        Assert.Single(vm.Krediler);
        Assert.NotNull(vm.Secili);

        api.SilmeHatasi = null;
        await Sil(vm, "Yanlış giriş");
        Assert.Equal(2, api.Silmeler.Count);
        Assert.Equal(api.Silmeler[0].Govde.IstekId, api.Silmeler[1].Govde.IstekId);
        Assert.Empty(vm.Krediler);
    }

    [Fact]
    public async Task Izleyici_krediyi_silemez()
    {
        var (vm, api) = await Kur(Rol.Izleyici);
        await Sil(vm, "Yanlış giriş");
        Assert.Empty(api.Silmeler);
        Assert.Single(vm.Krediler);
    }
}
