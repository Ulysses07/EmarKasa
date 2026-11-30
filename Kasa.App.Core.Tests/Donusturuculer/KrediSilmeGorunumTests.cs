using Kasa.App.Views;
using Microsoft.Maui;

namespace Kasa.App.Core.Tests;

/// <summary>Krediler sayfasında "Krediyi sil" (docs/specs/2026-11-30-kredi-silme.md): yalnız kredi seçiliyken ve editörde görünür,
/// tehlikeli (kırmızı yazılı) ikincil düğmedir; yeşil ana düğme sayısını değiştirmez.</summary>
public class KrediSilmeGorunumTests
{
    private static Button SilDugmesi(Page sayfa) => sayfa.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Krediyi sil");

    [Fact]
    public async Task Secili_kredide_kirmizi_Krediyi_sil_dugmesi_gorunur_secim_yokken_gizli()
    {
        GorunumOrtami.Kur();
        var secili = await DugmeVeRenkKurallariTests.SayfaKur("Krediler · seçili");
        var sil = SilDugmesi(secili);
        Assert.True(DugmeVeRenkKurallariTests.Gorunur(sil));
        Assert.Same((Style)Application.Current!.Resources["BtnDanger"], sil.Style);

        var bos = await DugmeVeRenkKurallariTests.SayfaKur("Krediler");
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(SilDugmesi(bos)));
    }
}
