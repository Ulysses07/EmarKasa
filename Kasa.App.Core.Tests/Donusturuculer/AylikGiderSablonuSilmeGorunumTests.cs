using Kasa.App.Views;
using Microsoft.Maui;

namespace Kasa.App.Core.Tests;

/// <summary>Aylık giderlerde "Şablonu sil" (docs/specs/2026-11-30-aylik-gider-sablonu-silme.md): şablon formunun düğme satırında, yalnız
/// var olan şablon düzenlenirken (yeni şablonda değil) ve editörde görünür; tehlikeli (kırmızı yazılı) ikincil düğmedir, yeşil ana
/// düğme sayısını değiştirmez.</summary>
public class AylikGiderSablonuSilmeGorunumTests
{
    private static Button SilDugmesi(Page sayfa) => sayfa.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Şablonu sil");

    [Fact]
    public async Task Var_olan_sablon_duzenlenirken_kirmizi_Sablonu_sil_dugmesi_gorunur_yeni_sablonda_ve_form_kapaliyken_gizli()
    {
        GorunumOrtami.Kur();
        var duzenleme = await DugmeVeRenkKurallariTests.SayfaKur("Aylık giderler · şablon düzenleme");
        var sil = SilDugmesi(duzenleme);
        Assert.True(DugmeVeRenkKurallariTests.Gorunur(sil));
        Assert.Same((Style)Application.Current!.Resources["BtnDanger"], sil.Style);

        Assert.False(DugmeVeRenkKurallariTests.Gorunur(SilDugmesi(await DugmeVeRenkKurallariTests.SayfaKur("Aylık giderler · yeni şablon"))));
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(SilDugmesi(await DugmeVeRenkKurallariTests.SayfaKur("Aylık giderler"))));
    }
}
