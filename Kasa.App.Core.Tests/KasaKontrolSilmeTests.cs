using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Kasa kontrolü silme (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 2): seçili kontrol gerekçeyle silinir, geçmişten
/// kalkar, "değişenler" kartı kapanır; gerekçesiz istek gitmez; sunucu reddederse kontrol kalır ve yeniden deneme aynı istek kimliğini
/// kullanır; izleyici silemez; gerekçe penceresi açıkken seçim değişirse silinmez.</summary>
public class KasaKontrolSilmeTests
{
    private static KasaKontrolDto Kontrol(int id, int gun) => new(id, new DateTimeOffset(2026, 9, gun, 12, 0, 0, TimeSpan.FromHours(3)), 100, 90, -10, "Sayım");

    private static async Task<(KasaKontrolViewModel Vm, KasaKontrolVeAylikGiderTests.Sahte Api)> Kur(Rol rol = Rol.Editor)
    {
        var api = new KasaKontrolVeAylikGiderTests.Sahte { Gecmis = [Kontrol(1, 20), Kontrol(2, 21)] };
        var vm = new KasaKontrolViewModel(api, TestOturumu.Ac(rol));
        await vm.YukleAsync();
        await vm.IncelemeAsync(vm.Gecmis[0]);
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: kontrol pencere açılmadan yakalanır, onaydan sonra o kontrolle silme istenir.</summary>
    private static Task Sil(KasaKontrolViewModel vm, string gerekce, Func<Task>? pencereAcikken = null, bool bosGerekce = false)
    {
        var satir = vm.Secili!;
        return vm.GerekceyleAsync(async () => { if (pencereAcikken is not null) await pencereAcikken(); return gerekce; }, (g, o) => vm.SilAsync(satir, g, o), bosGerekce);
    }

    [Fact]
    public async Task Secili_kontrol_gerekceyle_silinir_listeden_kalkar_degisenler_karti_kapanir()
    {
        var (vm, api) = await Kur();
        var k1 = vm.Gecmis[0].Veri;

        await Sil(vm, " Yanlış sayım ");

        var (id, govde) = Assert.Single(api.KontrolSilmeleri);
        Assert.Equal((k1.Id, k1.Surum, "Yanlış sayım"), (id, govde.Surum, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.Single(vm.Gecmis);
        Assert.Null(vm.Secili);
        Assert.Null(vm.SonrasiOzeti);
        Assert.Equal("Kasa kontrolü silindi. Kasa ve kanal bakiyeleri değişmedi.", vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Gerekcesiz_istek_gitmez()
    {
        var (vm, api) = await Kur();
        await Sil(vm, "  ", bosGerekce: true);
        Assert.Empty(api.KontrolSilmeleri);
        Assert.Equal("Silme nedenini yazın.", vm.Hata);
        Assert.Equal(2, vm.Gecmis.Count);
    }

    [Fact]
    public async Task Sunucu_reddederse_kontrol_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        api.KontrolSilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, "Kontrol kaydı değişmiş. Yenileyin.");
        await Sil(vm, "Yanlış sayım");
        Assert.Equal("Kontrol kaydı değişmiş. Yenileyin.", vm.Hata);
        Assert.Equal(2, vm.Gecmis.Count);
        Assert.NotNull(vm.Secili);

        api.KontrolSilmeHatasi = null;
        await Sil(vm, "Yanlış sayım");
        Assert.Equal(2, api.KontrolSilmeleri.Count);
        Assert.Equal(api.KontrolSilmeleri[0].Girdi.IstekId, api.KontrolSilmeleri[1].Girdi.IstekId);
        Assert.Single(vm.Gecmis);
    }

    [Fact]
    public async Task Gerekce_penceresi_acikken_secim_degisirse_silinmez()
    {
        var (vm, api) = await Kur();
        var ikinci = vm.Gecmis[1];

        await Sil(vm, "Yanlış sayım", () => vm.IncelemeAsync(ikinci));

        Assert.Empty(api.KontrolSilmeleri);
        Assert.Equal(2, vm.Gecmis.Count);
        Assert.Equal(ikinci.Veri.Id, vm.Secili!.Veri.Id);
        Assert.Equal("Seçili kontrol değişti. Silmek istediğiniz kontrolü yeniden seçip tekrar deneyin.", vm.Hata);
    }

    [Fact]
    public async Task Izleyici_silemez()
    {
        var (vm, api) = await Kur(Rol.Izleyici);
        await vm.SilAsync(vm.Gecmis[0], "Yanlış sayım", vm.OturumNesli);
        Assert.Empty(api.KontrolSilmeleri);
        Assert.Equal(2, vm.Gecmis.Count);
        // İzleyicide silme sessizce yok sayılır: ne hata ne başarı iletisi görünür, seçim yerinde kalır.
        Assert.Null(vm.Hata);
        Assert.Null(vm.Mesaj);
        Assert.NotNull(vm.Secili);
    }
}
