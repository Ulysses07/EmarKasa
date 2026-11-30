namespace Kasa.App.Core.Tests;

/// <summary>İşlemler'in kanal geliri kartında "Dönem gelirini sil" (docs/specs/2026-11-30-kanal-geliri-silme.md): kırmızı yazılı tehlikeli
/// düğme, yalnız silinebilir dönem geliri varken görünür, kaydet düğmesinin yanındadır; yeşil ana düğme eklemez.</summary>
public class KanalGeliriSilmeGorunumTests
{
    [Fact]
    public void Gelir_kartinda_kirmizi_Donem_gelirini_sil_dugmesi_silinebilirken_gorunur()
    {
        var xaml = GorunumOrtami.Oku("Views/IslemlerPage.xaml");
        var bas = xaml.IndexOf("Text=\"Dönem gelirini sil\"", StringComparison.Ordinal);
        Assert.True(bas > 0, "Dönem gelirini sil düğmesi yok");
        var dugme = xaml[xaml.LastIndexOf("<Button", bas, StringComparison.Ordinal)..(xaml.IndexOf("/>", bas, StringComparison.Ordinal) + 2)];
        Assert.Contains("Style=\"{StaticResource BtnDanger}\"", dugme);
        Assert.Contains("IsVisible=\"{Binding GelenSilinebilir}\"", dugme);
        Assert.Contains("Clicked=\"GelenSilTiklandi\"", dugme);
        Assert.True(xaml.IndexOf("Text=\"Dönem toplamını kaydet\"", StringComparison.Ordinal) < bas, "Sil düğmesi kaydetten sonra gelmeli");
    }
}
