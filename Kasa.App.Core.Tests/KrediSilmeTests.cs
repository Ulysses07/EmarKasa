using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Krediler'de kredi silme (docs/specs/2026-11-30-kredi-silme.md): seçili kredi gerekçeyle silinir, listeden kalkar, seçim
/// temizlenir; gerekçesiz istek gitmez; sunucu reddederse kredi kalır ve yeniden deneme aynı istek kimliğini kullanır; izleyici silemez;
/// gerekçe penceresi açıkken seçim değişirse (bildirim başka krediyi açtı) uyarıda adı geçmeyen kredi silinmez.</summary>
public class KrediSilmeTests
{
    private static async Task<(KrediTakipViewModel Vm, FinansTakipTests.Sahte Api)> Kur(Rol rol = Rol.Editor, int krediSayisi = 1)
    {
        var api = new FinansTakipTests.Sahte();
        if (krediSayisi > 1)
            api.KrediListesi = Enumerable.Range(0, krediSayisi).Select(i => api.Kredi with { Id = api.Kredi.Id + i, Ad = $"Kredi {i + 1}" }).ToList();
        var finans = new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] };
        var vm = new KrediTakipViewModel(api, finans, new AuthViewModel(new SahteApi()) { AktifRol = rol });
        await vm.YukleAsync();
        await vm.SecCommand.ExecuteAsync(vm.Krediler[0]);
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: kredi pencere açılmadan yakalanır, onaydan sonra o krediyle silme istenir.</summary>
    private static Task Sil(KrediTakipViewModel vm, string gerekce, Action? pencereAcikken = null, bool bosGerekce = false)
    {
        var kredi = vm.Secili!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.SilAsync(kredi, g, o), bosGerekce);
    }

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
        await Sil(vm, "  ", bosGerekce: true);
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
    public async Task Gerekce_penceresi_acikken_secim_degisirse_silinmez()
    {
        var (vm, api) = await Kur(krediSayisi: 2);
        Assert.Equal("Kredi 1", vm.Secili!.Ad);

        await Sil(vm, "Yanlış giriş", () => vm.SecCommand.Execute(vm.Krediler[1]));

        Assert.Empty(api.Silmeler);
        Assert.Equal("Kredi 2", vm.Secili!.Ad);
        Assert.Equal(2, vm.Krediler.Count);
        Assert.Equal("Seçili kredi değişti. Silmek istediğiniz krediyi yeniden seçip tekrar deneyin.", vm.Hata);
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
