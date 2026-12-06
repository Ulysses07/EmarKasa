using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Kasalar'daki yaklaşan ödemeler: ilk 5 olay görünür, "Tümünü göster (N)" geri kalanı açar (UX KS-01).</summary>
public class TakipOzetKisaListeTests
{
    private static readonly DateOnly Tarih = new(2026, 9, 23);

    private static async Task<TakipOzetViewModel> Yukle(int olaySayisi)
    {
        var olaylar = Enumerable.Range(1, olaySayisi)
            .Select(i => new TakipOlayDto("Kart", 1, i, $"Olay {i}", Tarih.AddDays(i), 10, "Ekstre", false)).ToList();
        var api = new FinansTakipTests.Sahte { Ozet = new TakipOzetDto(Tarih, 0, 0, olaylar) };
        var vm = new TakipOzetViewModel(api, new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor });
        await vm.YukleAsync();
        return vm;
    }

    [Fact]
    public async Task Alti_olayda_ilk_bes_gorunur_dugme_tumunu_gostermeyi_sunar()
    {
        var vm = await Yukle(7);
        Assert.Equal(5, vm.GorunenOlaylar.Count);
        Assert.Equal("Olay 1", vm.GorunenOlaylar[0].Veri.Ad);
        Assert.True(vm.KisaListeDugmesiVar);
        Assert.Equal("Tümünü göster (7)", vm.KisaListeDugmesiMetni);
    }

    [Fact]
    public async Task Tumunu_goster_hepsini_acar_daha_az_goster_kapatir()
    {
        var vm = await Yukle(7);
        vm.KisaListeDegistirCommand.Execute(null);
        Assert.Equal(7, vm.GorunenOlaylar.Count);
        Assert.Equal("Daha az göster", vm.KisaListeDugmesiMetni);
        vm.KisaListeDegistirCommand.Execute(null);
        Assert.Equal(5, vm.GorunenOlaylar.Count);
        Assert.Equal("Tümünü göster (7)", vm.KisaListeDugmesiMetni);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task Bes_ya_da_daha_azda_dugme_yok_hepsi_gorunur(int sayi)
    {
        var vm = await Yukle(sayi);
        Assert.Equal(sayi, vm.GorunenOlaylar.Count);
        Assert.False(vm.KisaListeDugmesiVar);
    }

    [Fact]
    public async Task Yenilemede_acik_durum_korunur_ve_yeni_veri_yansir()
    {
        var vm = await Yukle(8);
        vm.KisaListeDegistirCommand.Execute(null);
        await vm.YukleAsync();
        Assert.Equal(8, vm.GorunenOlaylar.Count);
    }
}
