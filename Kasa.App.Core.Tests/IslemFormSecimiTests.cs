using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>İşlemler'de formun üstündeki "Gider / Kanal geliri" seçimi (UX İŞ-04) ve "Ortak" çipinin ipucu (İŞ-06).</summary>
public class IslemFormSecimiTests
{
    private static IslemlerViewModel Vm(SahteApi? api = null) => new(api ?? new SahteApi(), TestOturumu.Ac());

    [Fact]
    public void Varsayilan_gider_formu_gorunur_gelir_formu_gizlidir()
    {
        var vm = Vm();
        Assert.Equal(["Gider", "Kanal geliri"], vm.FormSecenekleri.Select(c => c.Ad));
        Assert.True(vm.FormSecenekleri[0].Secili);
        Assert.False(vm.FormSecenekleri[1].Secili);
        Assert.True(vm.GiderFormuGorunur);
        Assert.False(vm.GelirFormuGorunur);
    }

    [Fact]
    public void Kanal_geliri_secilince_formlar_yer_degistirir_cipler_secimi_tasir()
    {
        var vm = Vm();
        vm.SecFormCommand.Execute(vm.FormSecenekleri[1]);
        Assert.True(vm.GelirFormuGorunur);
        Assert.False(vm.GiderFormuGorunur);
        Assert.False(vm.FormSecenekleri[0].Secili);
        Assert.True(vm.FormSecenekleri[1].Secili);
        vm.SecFormCommand.Execute(vm.FormSecenekleri[0]);
        Assert.True(vm.GiderFormuGorunur);
        Assert.True(vm.FormSecenekleri[0].Secili);
    }

    [Fact]
    public void Gider_formundaki_yazilanlar_gelir_formuna_gecince_silinmez()
    {
        var vm = Vm();
        vm.DuzenCari = "Kargo";
        vm.SecFormCommand.Execute(vm.FormSecenekleri[1]);
        vm.SecFormCommand.Execute(vm.FormSecenekleri[0]);
        Assert.Equal("Kargo", vm.DuzenCari);
    }

    [Fact]
    public async Task Yeni_gider_formuna_doner()
    {
        var vm = Vm();
        vm.SecFormCommand.Execute(vm.FormSecenekleri[1]);
        await vm.YeniCommand.ExecuteAsync(null);
        Assert.True(vm.GiderFormuGorunur);
        Assert.True(vm.FormSecenekleri[0].Secili);
    }

    [Fact]
    public void Kaydi_duzenlemeye_acmak_gider_formuna_doner()
    {
        var vm = Vm();
        vm.SecFormCommand.Execute(vm.FormSecenekleri[1]);
        vm.Duzenle(new IslemDto(5, new DateOnly(2026, 3, 5), "Kargo", 75m, "MEZAT", GiderTipi.Cari, null));
        Assert.True(vm.GiderFormuGorunur);
    }

    [Fact]
    public void Gider_formunun_hatasi_gosterilecekse_gider_formu_acilir()
    {
        var vm = Vm();
        vm.SecFormCommand.Execute(vm.FormSecenekleri[1]);
        vm.Hatalar.Genel = "Bir hata";
        vm.Hatalar.GosterIste();
        Assert.True(vm.GiderFormuGorunur);
    }

    [Fact]
    public void Oturum_degisince_gider_formuna_donulur()
    {
        var auth = TestOturumu.Ac();
        var vm = new IslemlerViewModel(new SahteApi(), auth);
        vm.SecFormCommand.Execute(vm.FormSecenekleri[1]);
        TestOturumu.YeniOturum(auth, Rol.Editor);
        Assert.True(vm.GiderFormuGorunur);
    }

    [Fact]
    public async Task Yalniz_Ortak_cipi_ipucu_tasir_form_ve_filtrede()
    {
        var vm = Vm(new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0m)] });
        await vm.YukleAsync();
        Assert.Equal("Aktif kanallara bölünür", IslemlerViewModel.OrtakIpucu);
        Assert.All(vm.GiderKanallari, c => Assert.Equal(c.Ad == "Ortak" ? IslemlerViewModel.OrtakIpucu : "", c.Ipucu));
        Assert.All(vm.FiltreKanallari, c => Assert.Equal(c.Ad == "Ortak" ? IslemlerViewModel.OrtakIpucu : "", c.Ipucu));
        Assert.All(vm.GelenKanallari, c => Assert.Equal("", c.Ipucu));
    }
}

/// <summary>Sayfa kaynağı (MAUI'de ekran testi yok): seçim formun üstünde, kaydet satırı iki formda sabit altta (UX İŞ-04, T-07g).</summary>
public class IslemFormSecimiKaynakTests
{
    private static string Xaml() => GorunumOrtami.Oku("Views/IslemlerPage.xaml");

    [Fact]
    public void Form_secimi_kaydiricinin_ustunde_formlar_secime_baglidir()
    {
        var xaml = Xaml();
        var secim = xaml.IndexOf("ItemsSource=\"{Binding FormSecenekleri}\"", StringComparison.Ordinal);
        Assert.True(secim > 0 && secim < xaml.IndexOf("<ScrollView x:Name=\"FormKaydirici\"", StringComparison.Ordinal));
        Assert.Contains("x:Name=\"IslemFormu\" IsVisible=\"{Binding GiderFormuGorunur}\"", xaml);
        Assert.Contains("<Border Style=\"{StaticResource Card}\" Padding=\"0\" IsVisible=\"{Binding GelirFormuGorunur}\">", xaml);
    }

    [Fact]
    public void Gelir_kaydet_ve_sil_dugmeleri_sabit_alt_satirdadir()
    {
        var xaml = Xaml();
        var kaydiriciSonu = xaml.IndexOf("</ScrollView>", StringComparison.Ordinal);
        Assert.True(xaml.IndexOf("Command=\"{Binding GelenKaydetCommand}\"", StringComparison.Ordinal) > kaydiriciSonu);
        Assert.True(xaml.IndexOf("Clicked=\"GelenSilTiklandi\"", StringComparison.Ordinal) > kaydiriciSonu);
    }

    [Fact]
    public void Satir_eylem_dugmesi_normal_kucuk_dugme_ic_boslugunu_kullanir()
    {
        var xaml = Xaml();
        var bas = xaml.LastIndexOf("<Button", xaml.IndexOf("Text=\"⋯\"", StringComparison.Ordinal), StringComparison.Ordinal);
        var dugme = xaml[bas..xaml.IndexOf('>', bas)];
        Assert.Contains("Style=\"{StaticResource BtnKucuk}\"", dugme);
        Assert.DoesNotContain("Padding=", dugme);
        Assert.DoesNotContain("WidthRequest=\"40\"", dugme.Replace("MinimumWidthRequest", ""));
    }
}
