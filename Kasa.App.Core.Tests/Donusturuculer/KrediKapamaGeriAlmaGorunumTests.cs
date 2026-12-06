using Kasa.ApiClient;
using Kasa.App.Views;
using Microsoft.Maui;

namespace Kasa.App.Core.Tests;

/// <summary>Krediler sayfasında "Erken kapamayı geri al" (docs/specs/2026-12-05-kart-silme-geri-alma.md §4): yalnız etkin kapama
/// taksiti olan kredi seçiliyken ve editörde görünür, tehlikeli (kırmızı yazılı) düğmedir; sunucu önizlemesi pencereden önce alınır.</summary>
public class KrediKapamaGeriAlmaGorunumTests
{
    private static Button GeriAlDugmesi(Page sayfa) => sayfa.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Erken kapamayı geri al");

    private static async Task<Page> Kur(bool kapamali)
    {
        var api = new FinansTakipTests.Sahte();
        if (kapamali)
            api.Kredi = api.Kredi with
            {
                Taksitler = [.. api.Kredi.Taksitler, new KrediPlanTaksitDto(30, 9, api.Kredi.Taksitler[0].Tarih, 500, "Bekliyor", "Erken kapama: Banka", api.Kredi.KanalPaylari)]
            };
        var vm = new KrediTakipViewModel(api, new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] },
            new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor, GirisYapildi = true });
        await vm.YukleAsync();
        var sayfa = new KrediTakipPage(vm);
        await vm.SecCommand.ExecuteAsync(vm.Krediler[0]);
        return sayfa;
    }

    [Fact]
    public async Task Etkin_kapamali_kredide_kirmizi_dugme_gorunur_kapamasizda_gizli()
    {
        GorunumOrtami.Kur();
        var kapamali = GeriAlDugmesi(await Kur(true));
        Assert.True(DugmeVeRenkKurallariTests.Gorunur(kapamali));
        Assert.Same((Style)Application.Current!.Resources["BtnDanger"], kapamali.Style);

        Assert.False(DugmeVeRenkKurallariTests.Gorunur(GeriAlDugmesi(await Kur(false))));
    }

    [Fact]
    public void Onizleme_pencereden_once_alinir_ve_dugmeler_Geri_al_Vazgec()
    {
        var kod = GorunumOrtami.Oku("Views/KrediTakipPage.cs");
        var secili = kod.IndexOf("vm.Secili is not { } kredi", StringComparison.Ordinal);
        var onizleme = kod.IndexOf("KapamaGeriAlmaOnizleAsync(", StringComparison.Ordinal);
        var pencere = kod.IndexOf("DisplayPromptAsync(\"Erken kapamayı geri al\"", StringComparison.Ordinal);
        Assert.True(secili >= 0 && secili < onizleme && onizleme < pencere, $"{secili} < {onizleme} < {pencere}");
        Assert.Contains("\"Geri al\", \"Vazgeç\"", kod);
    }
}
