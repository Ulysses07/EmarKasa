using System.Text.RegularExpressions;
using Kasa.ApiClient;
using Microsoft.Maui;

namespace Kasa.App.Core.Tests;

/// <summary>Alışlar sayfasında "Alışı sil" (docs/specs/2026-11-30-alis-silme.md): silme alanı sayfanın gerçek XAML'inden yüklenir.
/// Düğme yalnız editörde ve ödemesiz açık alışta görünür, tehlikeli (kırmızı yazılı) ikincil düğmedir, yeşil ana düğme sayısını
/// değiştirmez; ödemeli alışta düğme yerine ödeme iptali söylenir. Sayfa alışı gerekçe penceresi açılmadan yakalar ve tek pencereyle
/// hem uyarır hem gerekçe ister.</summary>
public class AlisSilmeGorunumTests
{
    private const string Uyari = "Ödemesi olan alış silinemez; önce ödemeleri iptal edin.";

    /// <summary>Kod-arkası olmayan parçada olay işleyicisi bağlanamaz: tıklama kod-arkası denetiminde ayrıca sınanır.</summary>
    private static string SilmeAlani()
    {
        var m = Regex.Match(GorunumOrtami.Oku("Views/AlislarPage.xaml"),
            @"<VerticalStackLayout[^>]*IsVisible=""\{Binding SilmeAlaniGorunur\}""[^>]*>.*?</VerticalStackLayout>", RegexOptions.Singleline);
        Assert.True(m.Success, "AlislarPage.xaml: silme alanı bulunamadı.");
        Assert.Contains("Clicked=\"AlisSilTiklandi\"", m.Value);
        return Regex.Replace(m.Value, @"\sClicked=""[^""]*""", "");
    }

    private static async Task<(AlislarViewModel Vm, ContentView Alan)> Kur(Rol rol)
    {
        GorunumOrtami.Kur();
        var odemeli = AlislarViewModelTests.Alis("Onaylandi", 25m) with { Id = 9, Odemeler = [new AlisOdemeDto(1, 90, new(2026, 9, 21), 25m, null, false, [])] };
        var vm = new AlislarViewModel(new AlislarViewModelTests.SahteAlisApi { Liste = [AlislarViewModelTests.Alis(), odemeli] }, new SahteApi(), TestOturumu.Ac(rol));
        await vm.YukleAsync();
        return (vm, GorunumOrtami.Yukle(SilmeAlani(), vm));
    }

    private static Button Dugme(ContentView alan) => alan.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Alışı sil");
    private static Label UyariEtiketi(ContentView alan) => alan.GetVisualTreeDescendants().OfType<Label>().Single(l => l.Text == Uyari);

    [Fact]
    public async Task Odemesiz_acik_alista_kirmizi_Alisi_sil_gorunur_odemelide_uyari_secim_yokken_hicbiri()
    {
        var (vm, alan) = await Kur(Rol.Editor);
        var sil = Dugme(alan);
        Assert.Same((Style)Application.Current!.Resources["BtnDanger"], sil.Style);
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(sil));
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(UyariEtiketi(alan)));

        await vm.SecCommand.ExecuteAsync(vm.Alislar.Single(a => a.Veri.Id == 7));
        Assert.True(DugmeVeRenkKurallariTests.Gorunur(sil));
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(UyariEtiketi(alan)));
        Assert.DoesNotContain(alan.GetVisualTreeDescendants().OfType<Button>(), b => ReferenceEquals(b.Style, Application.Current!.Resources["BtnPrimary"]));

        vm.IdIleSec(9);
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(sil));
        Assert.True(DugmeVeRenkKurallariTests.Gorunur(UyariEtiketi(alan)));
    }

    [Theory]
    [InlineData(Rol.Alici)]
    [InlineData(Rol.Izleyici)]
    public async Task Editor_olmayan_rolde_silme_alani_gorunmez(Rol rol)
    {
        var (vm, alan) = await Kur(rol);
        await vm.SecCommand.ExecuteAsync(vm.Alislar.Single(a => a.Veri.Id == 7));
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(Dugme(alan)));
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(UyariEtiketi(alan)));
    }

    /// <summary>Kod-arkası: alış pencere açılmadan yakalanır (pencere açıkken seçim değişirse model silmez), tek pencere hem uyarır hem
    /// gerekçe ister ("Sil" / "Vazgeç"); boş gerekçe modele gider ki "Silme nedenini yazın." görünsün.</summary>
    [Fact]
    public void Sayfa_alisi_pencere_acilmadan_yakalar_tek_pencereyle_uyarir_ve_gerekce_ister()
    {
        var kod = GorunumOrtami.Oku("Views/AlislarPage.xaml.cs");
        var govde = Regex.Match(kod, @"void AlisSilTiklandi\(.*?\n    \}", RegexOptions.Singleline).Value;
        Assert.False(string.IsNullOrEmpty(govde), "AlislarPage.xaml.cs: AlisSilTiklandi bulunamadı.");
        var yakalama = govde.IndexOf("_vm.Secili is not { } alis", StringComparison.Ordinal);
        Assert.InRange(yakalama, 0, govde.IndexOf("DisplayPromptAsync(", StringComparison.Ordinal));
        Assert.Contains("Bu işlem geri alınamaz. Silme nedenini yazın.", govde);
        Assert.Contains("\"Sil\", \"Vazgeç\"", govde);
        Assert.Contains("_vm.SilAsync(alis, gerekce, oturum)", govde);
        Assert.Contains("bosGerekceGecerli: true", govde);
    }
}
