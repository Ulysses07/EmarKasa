using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>AY-03: takip başlangıcından önceki ay, yalnız yüklenen rapor gerçekten boşsa boş durum gösterir. Eski veritabanlarında takip
/// öncesi tarihli giderler sunucuda aylık raporda uyarıyla kalır (K1); o ay normal raporla görünür ve "‹" hiçbir zaman kapanmaz.
/// Başlangıç tarihi ayarlardan (GET /api/ayarlar) gelir. Tarihler uydurmadır.</summary>
public class AylikTakipOncesiTests
{
    private static AyarlarDto Ayar(DateOnly baslangic) => new(baslangic, 0m, false);
    private static AylikRaporDto Bos(int yil, int ay) => new(yil, ay, [new KanalAylikDto("MEZAT", 0m, 0m, 0m, 0m, 0m, 0m)]);
    private static AylikRaporDto EskiGiderli(int yil, int ay) => new(yil, ay, [new KanalAylikDto("MEZAT", 0m, 0m, 5100m, 0m, 0m, -5100m)],
        VeriSagligiUyarisi: "Takip başlangıcından önce tarihli giderler var.");

    private static AylikViewModel Vm(SahteApi api, int yil, int ay) => new(api) { Yil = yil, Ay = ay };
    private static readonly AyarlarDto Mart = Ayar(new DateOnly(2026, 3, 15));

    [Fact]
    public async Task Takibin_ilk_ayinda_onceki_ay_acik()
    {
        var vm = Vm(new SahteApi { AylikRapor = Bos(2026, 3), AyarlarSonuc = Mart }, 2026, 3);
        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
        Assert.True(vm.OncekiAyCommand.CanExecute(null));
        await vm.OncekiAyCommand.ExecuteAsync(null);
        Assert.Equal((2026, 2), (vm.Yil, vm.Ay));
    }

    [Fact]
    public async Task Takip_oncesi_ay_tutarli_ve_uyarili_raporla_gorunur_bos_durum_gizli()
    {
        var vm = Vm(new SahteApi { AylikRapor = EskiGiderli(2026, 2), AyarlarSonuc = Mart }, 2026, 2);

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
        Assert.Null(vm.TakipOncesiMetni);
        Assert.True(vm.VeriVar);
        Assert.True(vm.VeriSagligiUyarisiVar);
        Assert.True(vm.OncekiAyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Takip_oncesi_ay_tamamen_bossa_bos_durum_metni_verir()
    {
        var vm = Vm(new SahteApi { AylikRapor = Bos(2026, 2), AyarlarSonuc = Mart }, 2026, 2);

        await vm.YukleAsync();

        Assert.True(vm.TakipOncesi);
        Assert.Equal("Takip mart 2026 ayında başladı; önceki aylar için kayıt yok.", vm.TakipOncesiMetni);
        Assert.True(vm.OncekiAyCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("genelGider")]
    [InlineData("genelGelir")]
    [InlineData("dagilim")]
    [InlineData("kredi")]
    [InlineData("dondurulmus")]
    public async Task Baska_bir_kalem_ya_da_kilit_varsa_bos_durum_gosterilmez(string ne)
    {
        var r = Bos(2026, 2);
        r = ne switch
        {
            "genelGider" => r with { GenelGider = 10m },
            "genelGelir" => r with { GenelGelir = 10m },
            "dagilim" => r with { DagilimBekleyenTutar = 10m },
            "kredi" => r with { KrediGirisi = 10m },
            _ => r with { Dondurulmus = true },
        };
        var vm = Vm(new SahteApi { AylikRapor = r, AyarlarSonuc = Mart }, 2026, 2);

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
    }

    [Fact]
    public async Task Rapor_yuklenmedi_ya_da_hata_verdiyse_bos_durum_gosterilmez()
    {
        var api = new SahteApi { AylikGetir = (_, _) => Task.FromException<AylikRaporDto>(new KasaApiException(HttpStatusCode.InternalServerError)), AyarlarSonuc = Mart };
        var vm = Vm(api, 2026, 2);

        await vm.YukleAsync();

        Assert.Null(vm.Rapor);
        Assert.False(vm.TakipOncesi);
    }

    [Fact]
    public async Task Bos_takip_oncesi_aydan_takipli_aya_gecince_bos_durum_kalkar()
    {
        var api = new SahteApi { AylikGetir = (y, a) => Task.FromResult(Bos(y, a)), AyarlarSonuc = Mart };
        var vm = Vm(api, 2026, 2);
        await vm.YukleAsync();
        Assert.True(vm.TakipOncesi);

        await vm.SonrakiAyCommand.ExecuteAsync(null);

        Assert.False(vm.TakipOncesi);
    }

    [Fact]
    public async Task Ayarlar_alinamazsa_bos_durum_yok_ve_rapor_hatasi_degismez()
    {
        var vm = Vm(new SahteApi { AylikRapor = Bos(2026, 3) }, 2026, 3);   // AyarlarSonuc yok: sahte yanıt null

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
        Assert.Null(vm.TakipOncesiMetni);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Ayarlar_hata_verirse_sayfaya_yazilmaz()
    {
        var api = new SahteApi { AylikGetir = (y, a) => Task.FromResult(Bos(y, a)) };
        api.YuklemeHatasi = new KasaApiException(HttpStatusCode.InternalServerError);
        var vm = Vm(api, 2026, 3);

        await vm.YukleAsync();

        Assert.False(vm.TakipOncesi);
    }
}
