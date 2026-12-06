using System.Text.RegularExpressions;

namespace Kasa.App.Core.Tests;

/// <summary>Ayarlar > Kullanıcılar'daki alıcı hesapları alanında satırdaki "Sil": satır şablonu kırmızı düğmeyi taşır; kod-arkası hesabı gerekçe penceresi
/// açılmadan yakalar ve tek pencereyle hem uyarır hem gerekçe ister.</summary>
public class AliciSilmeGorunumTests
{
    [Fact]
    public void Alici_satir_sablonu_kirmizi_Sil_dugmesini_tasir()
    {
        var xaml = GorunumOrtami.Oku("Views/AliciHesaplariAlani.xaml");
        var m = Regex.Match(xaml, @"<DataTemplate x:DataType=""api:AliciDto"">.*?</DataTemplate>", RegexOptions.Singleline);
        Assert.True(m.Success, "AliciHesaplariAlani.xaml: alıcı satır şablonu bulunamadı.");
        Assert.Contains("Text=\"Sil\"", m.Value);
        Assert.Contains("Clicked=\"AliciSilTiklandi\"", m.Value);
        Assert.Contains("CommandParameter=\"{Binding .}\"", m.Value);
        Assert.Contains("BtnDanger", m.Value);
    }

    [Fact]
    public void Sayfa_hesabi_pencere_acilmadan_yakalar_tek_pencereyle_uyarir_ve_gerekce_ister()
    {
        var kod = GorunumOrtami.Oku("Views/AliciHesaplariAlani.xaml.cs");
        var govde = Regex.Match(kod, @"void AliciSilTiklandi\(.*?\n    \}", RegexOptions.Singleline).Value;
        Assert.False(string.IsNullOrEmpty(govde), "AliciHesaplariAlani.xaml.cs: AliciSilTiklandi bulunamadı.");
        var yakalama = govde.IndexOf("CommandParameter: AliciDto alici", StringComparison.Ordinal);
        Assert.InRange(yakalama, 0, govde.IndexOf("DisplayPromptAsync(", StringComparison.Ordinal));
        Assert.Contains("Bu işlem geri alınamaz. Silme nedenini yazın.", govde);
        Assert.Contains("\"Sil\", \"Vazgeç\"", govde);
        Assert.Contains("_vm.AliciSilAsync(alici, gerekce, oturum)", govde);
        Assert.Contains("bosGerekceGecerli: true", govde);
    }
}
