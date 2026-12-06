using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>AY-03: takip başlangıcından önceki aylar sessizce 0,00 satırlarıyla görünmez; Aylık boş durum söyler ve "‹" takibin ilk
/// ayında kapanır. Başlangıç tarihi ayarlardan (GET /api/ayarlar, izleyiciye de açık) gelir; alınamazsa gezinme sınırsız kalır.
/// Tarihler uydurmadır.</summary>
public class AylikTakipOncesiTests
{
    private static AyarlarDto Ayar(DateOnly baslangic) => new(baslangic, 0m, false);
    private static AylikRaporDto Rapor(int yil, int ay) => new(yil, ay, new List<KanalAylikDto>());

    private static AylikViewModel Vm(SahteApi api, int yil, int ay) => new(api) { Yil = yil, Ay = ay };

    [Fact]
    public async Task Takibin_ilk_ayinda_onceki_ay_kapali_sonraki_acik()
    {
        var api = new SahteApi { AylikRapor = Rapor(2026, 3), AyarlarSonuc = Ayar(new DateOnly(2026, 3, 15)) };
        var vm = Vm(api, 2026, 3);

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
        Assert.False(vm.OncekiAyCommand.CanExecute(null));
        Assert.True(vm.SonrakiAyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Takipten_sonraki_ayda_onceki_ay_acik_ve_ilk_aya_inince_kapanir()
    {
        var api = new SahteApi { AylikRapor = Rapor(2026, 4), AyarlarSonuc = Ayar(new DateOnly(2026, 3, 15)) };
        var vm = Vm(api, 2026, 4);
        await vm.YukleAsync();
        Assert.True(vm.OncekiAyCommand.CanExecute(null));

        await vm.OncekiAyCommand.ExecuteAsync(null);

        Assert.Equal((2026, 3), (vm.Yil, vm.Ay));
        Assert.False(vm.OncekiAyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Yil_basinda_takip_baslayan_ayda_onceki_ay_gecilmez()
    {
        var api = new SahteApi { AylikRapor = Rapor(2026, 1), AyarlarSonuc = Ayar(new DateOnly(2026, 1, 1)) };
        var vm = Vm(api, 2026, 1);
        await vm.YukleAsync();

        Assert.False(vm.OncekiAyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Takipten_onceki_ay_bos_durum_metni_verir_ve_onceki_ay_kapali_kalir()
    {
        var api = new SahteApi { AylikRapor = Rapor(2026, 2), AyarlarSonuc = Ayar(new DateOnly(2026, 3, 15)) };
        var vm = Vm(api, 2026, 2);

        await vm.YukleAsync();

        Assert.True(vm.TakipOncesi);
        Assert.Equal("Takip mart 2026 ayında başladı; önceki aylar için kayıt yok.", vm.TakipOncesiMetni);
        Assert.False(vm.OncekiAyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Takip_oncesinden_takipli_aya_gecince_bos_durum_kalkar()
    {
        var api = new SahteApi { AylikRapor = Rapor(2026, 2), AyarlarSonuc = Ayar(new DateOnly(2026, 3, 15)) };
        var vm = Vm(api, 2026, 2);
        await vm.YukleAsync();
        var duyurulan = new List<string?>();
        vm.PropertyChanged += (_, e) => duyurulan.Add(e.PropertyName);

        await vm.SonrakiAyCommand.ExecuteAsync(null);

        Assert.False(vm.TakipOncesi);
        Assert.Contains(nameof(AylikViewModel.TakipOncesi), duyurulan);
    }

    [Fact]
    public async Task Ayarlar_alinamazsa_gezinme_sinirsiz_ve_rapor_hatasi_degismez()
    {
        var api = new SahteApi { AylikRapor = Rapor(2026, 3) };   // AyarlarSonuc yok: sahte yanıt null
        var vm = Vm(api, 2026, 3);

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
        Assert.Null(vm.TakipOncesiMetni);
        Assert.True(vm.OncekiAyCommand.CanExecute(null));
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Ayarlar_hata_verirse_sayfaya_yazilmaz()
    {
        var api = new SahteApi { AylikGetir = (y, a) => Task.FromResult(Rapor(y, a)), AyarlarSonuc = null };
        api.YuklemeHatasi = new KasaApiException(HttpStatusCode.InternalServerError);
        var vm = Vm(api, 2026, 3);

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
        Assert.True(vm.OncekiAyCommand.CanExecute(null));
    }
}
