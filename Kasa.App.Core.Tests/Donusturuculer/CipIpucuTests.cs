using System.Collections.ObjectModel;
using Microsoft.Maui.Controls;

namespace Kasa.App.Core.Tests;

/// <summary>CipGrubu: ipucu taşıyan çip (İşlemler'deki "Ortak") fare ipucu ve ekran okuyucu ipucu alır; ipucu olmayan çip değişmez.</summary>
public class CipIpucuTests
{
    private const string Ipucu = "Aktif kanallara bölünür";

    private static (Kasa.App.Controls.CipGrubu Grup, ObservableCollection<SecimCipi> Cipler) Kur()
    {
        GorunumOrtami.Kur();
        var cipler = new ObservableCollection<SecimCipi> { new("MEZAT"), new("Ortak") { Ipucu = Ipucu } };
        var grup = new Kasa.App.Controls.CipGrubu();
        BindableLayout.SetItemsSource(grup, cipler);
        return (grup, cipler);
    }

    [Fact]
    public void Ipuculu_cipte_fare_ipucu_ve_ekran_okuyucu_ipucu_var_digerinde_yok()
    {
        var (grup, _) = Kur();
        var mezat = (Button)grup.Children[0];
        var ortak = (Button)grup.Children[1];
        Assert.Null(ToolTipProperties.GetText(mezat));
        Assert.Equal("Seçili değil", SemanticProperties.GetHint(mezat));
        Assert.Equal(Ipucu, ToolTipProperties.GetText(ortak));
        Assert.Equal("Seçili değil. " + Ipucu, SemanticProperties.GetHint(ortak));
    }

    [Fact]
    public void Ipuculu_cip_secilince_ekran_okuyucu_ipucu_secili_artı_ipucu_olur()
    {
        var (grup, cipler) = Kur();
        var ortak = (Button)grup.Children[1];
        cipler[1].Secili = true;
        Assert.Equal("Seçili. " + Ipucu, SemanticProperties.GetHint(ortak));
        cipler[1].Secili = false;
        Assert.Equal("Seçili değil. " + Ipucu, SemanticProperties.GetHint(ortak));
    }
}
