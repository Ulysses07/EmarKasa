using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Kartlar'da kredi kartı silme (docs/specs/2026-11-30-kredi-karti-silme.md): seçili takipteki kart gerekçeyle silinir,
/// listeden kalkar, seçim ve açık form temizlenir; gerekçesiz istek gitmez; sunucu reddederse kart kalır ve yeniden deneme aynı istek
/// kimliğini kullanır; izleyici ve takipte olmayan eski kart silinemez; gerekçe penceresi açıkken seçim değişirse (bildirim başka
/// kartı açtı) uyarıda adı geçmeyen kart silinmez.</summary>
public class KrediKartiSilmeTests
{
    private static async Task<(KartTakipViewModel Vm, FinansTakipTests.Sahte Api)> Kur(Rol rol = Rol.Editor, int kartSayisi = 1, bool yeniTakip = true)
    {
        var api = new FinansTakipTests.Sahte();
        api.KartListesi = Enumerable.Range(0, kartSayisi).Select(i => api.Kart with { Id = api.Kart.Id + i, Ad = $"Kart {i + 1}", YeniTakip = yeniTakip }).ToList();
        var finans = new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] };
        var vm = new KartTakipViewModel(api, finans, new AuthViewModel(new SahteApi()) { AktifRol = rol });
        await vm.YukleAsync();
        vm.Sec(vm.Kartlar[0]);
        vm.FormAcCommand.Execute(KartFormu.KartBilgisi);
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: kart pencere açılmadan yakalanır, onaydan sonra o kartla silme istenir.</summary>
    private static Task Sil(KartTakipViewModel vm, string gerekce, Action? pencereAcikken = null, bool bosGerekce = false)
    {
        var kart = vm.Secili!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.SilAsync(kart, g, o), bosGerekce);
    }

    [Fact]
    public async Task Secili_kart_gerekceyle_silinir_listeden_kalkar_secim_ve_form_temizlenir()
    {
        var (vm, api) = await Kur();
        var kart = vm.Secili!;
        Assert.Equal(KartFormu.KartBilgisi, vm.AcikForm);

        await Sil(vm, " Yanlış kart açıldı ");

        var (id, govde) = Assert.Single(api.KartSilmeleri);
        Assert.Equal((kart.Id, kart.Surum, "Yanlış kart açıldı"), (id, govde.Surum, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.Empty(vm.Kartlar);
        Assert.Null(vm.Secili);
        Assert.Equal(KartFormu.Yok, vm.AcikForm);
        Assert.Equal("Kart silindi.", vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Gerekcesiz_silme_istegi_gitmez()
    {
        var (vm, api) = await Kur();
        await Sil(vm, "  ", bosGerekce: true);
        Assert.Empty(api.KartSilmeleri);
        Assert.Equal("Silme nedenini yazın.", vm.Hata);
        Assert.Single(vm.Kartlar);
    }

    [Fact]
    public async Task Sunucu_reddederse_kart_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        const string ileti = "Kart silinemez; önce 1 ödemeyi Ödemeler sekmesinden gerekçeyle iptal edin.";
        api.KartSilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, ileti);
        await Sil(vm, "Yanlış kart");
        Assert.Equal(ileti, vm.Hata);
        Assert.Single(vm.Kartlar);
        Assert.NotNull(vm.Secili);

        api.KartSilmeHatasi = null;
        await Sil(vm, "Yanlış kart");
        Assert.Equal(2, api.KartSilmeleri.Count);
        Assert.Equal(api.KartSilmeleri[0].Govde.IstekId, api.KartSilmeleri[1].Govde.IstekId);
        Assert.Empty(vm.Kartlar);
    }

    [Fact]
    public async Task Gerekce_penceresi_acikken_secim_degisirse_silinmez()
    {
        var (vm, api) = await Kur(kartSayisi: 2);
        Assert.Equal("Kart 1", vm.Secili!.Ad);

        await Sil(vm, "Yanlış kart", () => vm.Sec(vm.Kartlar[1]));

        Assert.Empty(api.KartSilmeleri);
        Assert.Equal("Kart 2", vm.Secili!.Ad);
        Assert.Equal(2, vm.Kartlar.Count);
        Assert.Equal("Seçili kart değişti. Silmek istediğiniz kartı yeniden seçip tekrar deneyin.", vm.Hata);
    }

    [Fact]
    public async Task Izleyici_karti_silemez()
    {
        var (vm, api) = await Kur(Rol.Izleyici);
        await Sil(vm, "Yanlış kart");
        Assert.Empty(api.KartSilmeleri);
        Assert.Single(vm.Kartlar);
    }

    [Fact]
    public async Task Takipte_olmayan_eski_kart_silinmez()
    {
        var (vm, api) = await Kur(yeniTakip: false);
        await Sil(vm, "Yanlış kart");
        Assert.Empty(api.KartSilmeleri);
        Assert.Single(vm.Kartlar);
        Assert.Equal("Bu kart yeni takipte değil; eski kartlar bu ekrandan silinmez.", vm.Hata);
    }
}
