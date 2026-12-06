using Kasa.ApiClient;
using Kasa.App.Views;
using Microsoft.Maui;

namespace Kasa.App.Core.Tests;

/// <summary>Kartlar sayfasında "Kartı sil" (docs/specs/2026-11-30-kredi-karti-silme.md): yalnız takipteki kart seçiliyken ve editörde,
/// "Kartı düzenle" formunun "Kullanım durumu" bölümünde görünür; tehlikeli (kırmızı yazılı) ikincil düğmedir, yeşil ana düğme sayısını
/// değiştirmez. Yeni kart formunda ve takipte olmayan eski kartta gizlidir.</summary>
public class KrediKartiSilmeGorunumTests
{
    private static Button SilDugmesi(Page sayfa) => sayfa.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Kartı sil");

    private static async Task<(KartTakipViewModel Vm, KartTakipPage Sayfa)> Kur(bool yeniTakip = true)
    {
        var api = new FinansTakipTests.Sahte();
        api.Kart = api.Kart with { YeniTakip = yeniTakip };
        var vm = new KartTakipViewModel(api, new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] },
            new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor, GirisYapildi = true });
        await vm.YukleAsync();
        return (vm, new KartTakipPage(vm));
    }

    [Fact]
    public async Task Secili_kartta_kirmizi_Karti_sil_dugmesi_gorunur_secim_yokken_gizli()
    {
        GorunumOrtami.Kur();
        var secili = await DugmeVeRenkKurallariTests.SayfaKur("Kartlar · kart bilgisi");
        var sil = SilDugmesi(secili);
        Assert.True(DugmeVeRenkKurallariTests.Gorunur(sil));
        Assert.Same((Style)Application.Current!.Resources["BtnDanger"], sil.Style);

        var bos = await DugmeVeRenkKurallariTests.SayfaKur("Kartlar");
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(SilDugmesi(bos)));
    }

    [Fact]
    public async Task Yeni_kart_formunda_ve_takipte_olmayan_eski_kartta_Karti_sil_gizli()
    {
        GorunumOrtami.Kur();
        var (vm, sayfa) = await Kur();
        await vm.YeniKartAcCommand.ExecuteAsync(null);
        Assert.Equal(KartFormu.KartBilgisi, vm.AcikForm);
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(SilDugmesi(sayfa)));

        (vm, sayfa) = await Kur(yeniTakip: false);
        vm.Sec(vm.Kartlar[0]);
        vm.FormAcCommand.Execute(KartFormu.KartBilgisi);
        Assert.Equal(KartFormu.KartBilgisi, vm.AcikForm);
        Assert.False(DugmeVeRenkKurallariTests.Gorunur(SilDugmesi(sayfa)));
    }

    [Fact]
    public void Silme_uyarisi_PDF_ekstrelerinin_de_silinecegini_soyler()
    {
        var kod = GorunumOrtami.Oku("Views/KartTakipPage.cs");
        Assert.Contains("PDF İçe Aktarma'daki ekstreleri ve satırları da silinecek.", kod);
        Assert.Contains("Bu işlem geri alınamaz. Silme nedenini yazın.", kod);
        Assert.Contains("maxLength: 2000", kod);
    }
}
