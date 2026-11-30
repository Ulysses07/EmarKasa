using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>İşlemler'de kanal geliri silme (docs/specs/2026-11-30-kanal-geliri-silme.md): seçili dönem ve kanalın gelir satırı gerekçeyle
/// silinir, gelirler yeniden yüklenir; satır yokken ya da eski salt okunur grupta silme açılmaz; onay penceresi açıkken seçim ya da satır
/// değişirse silinmez; sunucu reddederse ileti gösterilir ve gelirler yeniden yüklenir.</summary>
public class KanalGeliriSilmeTests
{
    private static readonly DonemDto Hafta = new(new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 27), 2026, 9);

    private static async Task<(IslemlerViewModel Vm, SahteApi Api)> Kur(params GelenDto[] gelirler)
    {
        var api = new SahteApi
        {
            KanallarListe = [new(1, "MEZAT", true, 0, 0m), new(2, "PERAKENDE", true, 1, 0m)],
            DonemlerListe = [Hafta],
            GelenlerListe = gelirler,
        };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac(), zaman: new IslemEditorTests.SabitZaman(new DateOnly(2026, 9, 23)));
        await vm.YukleAsync();
        vm.SecGelenKanalCommand.Execute(vm.GelenKanallari.First(c => c.Ad == "MEZAT"));
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: silinecek satır pencere açılmadan alınır, onaydan sonra o satırla silme istenir.</summary>
    private static Task Sil(IslemlerViewModel vm, string gerekce, Action? pencereAcikken = null)
    {
        var gelir = vm.GelenSilinecek!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.GelenSilAsync(gelir, g, o), bosGerekceGecerli: true);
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
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.True(api.GelenlerIstekleri.Count > yuklemeler);
        Assert.Null(vm.Hata);
        Assert.StartsWith("Kanal geliri silindi: MEZAT", vm.GelenBilgi, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Satir_yokken_ya_da_eski_salt_okunur_grupta_silme_acilmaz()
    {
        var (bos, _) = await Kur();
        Assert.False(bos.GelenSilinebilir);
        Assert.Null(bos.GelenSilinecek);

        var (eski, _) = await Kur(new GelenDto(5, Hafta.Start, "MEZAT", 100m, KanalId: 1, EskiYinelenenGrup: true),
            new GelenDto(6, Hafta.Start, "MEZAT", 200m, KanalId: 1, EskiYinelenenGrup: true));
        Assert.False(eski.GelenSilinebilir);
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
