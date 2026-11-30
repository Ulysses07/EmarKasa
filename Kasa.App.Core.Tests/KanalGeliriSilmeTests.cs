using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>İşlemler'de kanal geliri silme (docs/specs/2026-11-30-kanal-geliri-silme.md): seçili dönem ve kanalın gelir satırı gerekçeyle
/// silinir, gelirler yeniden yüklenir; eski yinelenen grup bütün satırlarıyla birlikte silinir; satır yokken ya da izleyicide silme açılmaz;
/// onay penceresi açıkken seçim ya da satır değişirse silinmez; sunucu reddederse ileti gösterilir ve gelirler yeniden yüklenir.</summary>
public class KanalGeliriSilmeTests
{
    private static readonly DonemDto Hafta = new(new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 27), 2026, 9);

    private static Task<(IslemlerViewModel Vm, SahteApi Api)> Kur(params GelenDto[] gelirler) => Kur(TestOturumu.Ac(), gelirler);

    private static async Task<(IslemlerViewModel Vm, SahteApi Api)> Kur(AuthViewModel oturum, params GelenDto[] gelirler)
    {
        var api = new SahteApi
        {
            KanallarListe = [new(1, "MEZAT", true, 0, 0m), new(2, "PERAKENDE", true, 1, 0m)],
            DonemlerListe = [Hafta],
            GelenlerListe = gelirler,
        };
        var vm = new IslemlerViewModel(api, oturum, zaman: new IslemEditorTests.SabitZaman(new DateOnly(2026, 9, 23)));
        await vm.YukleAsync();
        vm.SecGelenKanalCommand.Execute(vm.GelenKanallari.First(c => c.Ad == "MEZAT"));
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: silinecek satırlar pencere açılmadan alınır, onaydan sonra o satırlarla silme istenir.</summary>
    private static Task Sil(IslemlerViewModel vm, string gerekce, Action? pencereAcikken = null)
    {
        var satirlar = vm.GelenSilinecekler!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.GelenSilAsync(satirlar, g, o), bosGerekceGecerli: true);
    }

    [Fact]
    public async Task Secili_donem_ve_kanalin_geliri_gerekceyle_silinir_gelirler_yeniden_yuklenir()
    {
        var (vm, api) = await Kur(new GelenDto(5, Hafta.Start, "MEZAT", 5000m, KanalId: 1, Surum: 6));
        Assert.True(vm.GelenSilinebilir);
        var yuklemeler = api.GelenlerIstekleri.Count;

        await Sil(vm, " Yanlış kanala girildi ");

        var (id, govde) = Assert.Single(api.GelenSilmeleri);
        Assert.Equal((5, 6, "Yanlış kanala girildi"), (id, govde.Surum, govde.Aciklama));
        Assert.Null(govde.EskiGrup);
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.True(api.GelenlerIstekleri.Count > yuklemeler);
        Assert.Null(vm.Hata);
        Assert.StartsWith("Kanal geliri silindi: MEZAT", vm.GelenBilgi, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Satir_yokken_ya_da_izleyicide_silme_acilmaz()
    {
        var (bos, _) = await Kur();
        Assert.False(bos.GelenSilinebilir);
        Assert.Null(bos.GelenSilinecekler);

        var (izleyici, _) = await Kur(TestOturumu.Ac(Rol.Izleyici), new GelenDto(5, Hafta.Start, "MEZAT", 100m, KanalId: 1, EskiYinelenenGrup: true),
            new GelenDto(6, Hafta.Start, "MEZAT", 200m, KanalId: 1, EskiYinelenenGrup: true));
        Assert.False(izleyici.GelenSilinebilir);
    }

    /// <summary>Eski yinelenen grup düzenlenemez ama bütün satırlarıyla birlikte silinebilir (sahip kararı, 30 Kasım 2026): istek grubun
    /// bir satırına gider ve gördüğü bütün satır kimliklerini taşır; sonra dönem normal gelir girişine açılır.</summary>
    [Fact]
    public async Task Eski_yinelenen_grup_butun_satirlariyla_birlikte_silinir()
    {
        var (vm, api) = await Kur(new GelenDto(6, Hafta.Start, "MEZAT", 200m, KanalId: 1, Surum: 1, EskiYinelenenGrup: true),
            new GelenDto(5, Hafta.Start, "MEZAT", 100m, KanalId: 1, Surum: 1, EskiYinelenenGrup: true),
            new GelenDto(7, Hafta.Start, "PERAKENDE", 900m, KanalId: 2, Surum: 2));
        Assert.True(vm.GelenSaltOkunur);
        Assert.True(vm.GelenSilinebilir);
        Assert.Equal(new[] { 6, 5 }, vm.GelenSilinecekler!.Select(s => s.Id).ToArray());
        Assert.Contains("grubu silip", vm.GelenBilgi, StringComparison.Ordinal);

        await Sil(vm, "Yinelenen kayıt");

        var (id, govde) = Assert.Single(api.GelenSilmeleri);
        Assert.Equal((6, 1, "Yinelenen kayıt"), (id, govde.Surum, govde.Aciklama));
        Assert.Equal(new[] { 5, 6 }, govde.EskiGrup);
        Assert.Null(vm.Hata);
        Assert.StartsWith("Eski gelir grubu silindi: MEZAT", vm.GelenBilgi, StringComparison.Ordinal);
        Assert.Contains("2 kayıt, toplam 300,00 ₺", vm.GelenBilgi, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gerekcesiz_silme_istegi_gitmez()
    {
        var (vm, api) = await Kur(new GelenDto(5, Hafta.Start, "MEZAT", 5000m, KanalId: 1, Surum: 6));
        await Sil(vm, "  ");
        Assert.Empty(api.GelenSilmeleri);
        Assert.Equal("Silme nedenini yazın.", vm.Hata);
    }

    [Fact]
    public async Task Pencere_acikken_kanal_degisirse_silinmez()
    {
        var (vm, api) = await Kur(new GelenDto(5, Hafta.Start, "MEZAT", 5000m, KanalId: 1, Surum: 6),
            new GelenDto(7, Hafta.Start, "PERAKENDE", 900m, KanalId: 2, Surum: 2));

        await Sil(vm, "Yanlış giriş", () => vm.SecGelenKanalCommand.Execute(vm.GelenKanallari.First(c => c.Ad == "PERAKENDE")));

        Assert.Empty(api.GelenSilmeleri);
        Assert.Equal("Seçili dönem geliri değişti. Dönemi ve kanalı yeniden seçip tekrar deneyin.", vm.Hata);
    }

    [Fact]
    public async Task Sunucu_reddederse_ileti_gosterilir_gelirler_yeniden_yuklenir()
    {
        var (vm, api) = await Kur(new GelenDto(5, Hafta.Start, "MEZAT", 5000m, KanalId: 1, Surum: 6));
        api.GelenSilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, "2026-09-30 tarihine kadar dönem kilitli.");
        var yuklemeler = api.GelenlerIstekleri.Count;

        await Sil(vm, "Yanlış giriş");

        Assert.Single(api.GelenSilmeleri);
        Assert.Equal("2026-09-30 tarihine kadar dönem kilitli.", vm.Hata);
        Assert.True(api.GelenlerIstekleri.Count > yuklemeler);
    }
}
