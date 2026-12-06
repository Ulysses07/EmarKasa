using System.Text.RegularExpressions;

namespace Kasa.App.Core.Tests;

/// <summary>Ayarlar sayfasının dört bölümü (D11, AR-05): Genel · Kanallar · Kullanıcılar · Yedek ve sürüm; başlıklarla ayrılır (sekme
/// yok). Alıcı hesapları Alışlar'dan Ayarlar > Kullanıcılar'a taşındı; Alışlar'da yalnız oraya giden bağlantı kaldı. MAUI'de görsel
/// test yoktur: sayfaların kaynak yapısı sınanır.</summary>
public class AyarlarBolumleriKaynakTests
{
    private static string Oku(string dosya) => GorunumOrtami.Oku("Views/" + dosya);

    [Fact]
    public void Bolum_basliklari_bu_sirayla_ikinci_duzey_baslik_olarak_gelir()
    {
        var xaml = Oku("AyarlarPage.xaml");
        var basliklar = Regex.Matches(xaml, @"<Label Text=""([^""]+)""[^>]*HeadingLevel=""Level2""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(new[] { "Genel", "Kanallar", "Kullanıcılar", "Yedek ve sürüm" }, basliklar);
        var yerler = new[] { "x:Name=\"GenelBolumu\"", "x:Name=\"KanallarBolumu\"", "x:Name=\"KullanicilarBolumu\"", "x:Name=\"YedekBolumu\"" }
            .Select(a => xaml.IndexOf(a, StringComparison.Ordinal)).ToList();
        Assert.All(yerler, y => Assert.True(y > 0));
        Assert.Equal(yerler.Order(), yerler);
        Assert.DoesNotContain("TabbedPage", xaml);
    }

    [Fact]
    public void Izleyici_sifresi_Kullanicilar_kanal_formu_Kanallar_genel_ayar_Genel_bolumundedir()
    {
        var xaml = Oku("AyarlarPage.xaml");
        int Bolum(string ad) => xaml.IndexOf($"x:Name=\"{ad}\"", StringComparison.Ordinal);
        Assert.InRange(xaml.IndexOf("Text=\"Genel ayar\"", StringComparison.Ordinal), Bolum("GenelBolumu"), Bolum("KanallarBolumu"));
        Assert.InRange(xaml.IndexOf("x:Name=\"KanalFormu\"", StringComparison.Ordinal), Bolum("KanallarBolumu"), Bolum("KullanicilarBolumu"));
        Assert.InRange(xaml.IndexOf("Text=\"İzleyici şifresi\"", StringComparison.Ordinal), Bolum("KullanicilarBolumu"), Bolum("YedekBolumu"));
    }

    [Fact]
    public void Kodla_kurulan_alanlar_kendi_bolumune_girer()
    {
        var kod = Oku("AyarlarPage.xaml.cs");
        Assert.Contains("GenelBolumu.Children.Add(KasaKontrolAlanlari.Esikler(esik))", kod);
        Assert.Contains("KullanicilarBolumu.Children.Add(new AliciHesaplariAlani(alici))", kod);
        Assert.Contains("KullanicilarBolumu.Children.Add(new GuvenlikAlani(guvenlik, this))", kod);
        Assert.Contains("YedekBolumu.Children.Add(new YedekVeSurumAlani(guvenlik, this,", kod);
        Assert.True(kod.IndexOf("new AliciHesaplariAlani", StringComparison.Ordinal) < kod.IndexOf("new GuvenlikAlani", StringComparison.Ordinal));
        Assert.Contains("_alici.YukleAsync()", kod);
    }

    [Fact]
    public void Ayarlar_bolum_istegini_sorgudan_alir_ve_Gorunur_yapici_ile_kaydirir()
    {
        var kod = Oku("AyarlarPage.xaml.cs");
        Assert.Contains("IQueryAttributable", kod);
        Assert.Contains("_bolumIstegi.Iste(query)", kod);
        Assert.Contains("_gorunur.Yap(hedef, KaydirmaHesabi.FormKaydirmasi)", kod);
    }

    [Fact]
    public void Alislar_alici_hesaplari_blogunu_tasimaz_yalniz_Ayarlar_baglantisi_vardir()
    {
        var xaml = Oku("AlislarPage.xaml");
        Assert.DoesNotContain("AliciHesapAlani", xaml);
        Assert.DoesNotContain("AliciKaydetCommand", xaml);
        Assert.DoesNotContain("Alıcı hesaplarını yönet", xaml);
        Assert.Matches(@"<Button[^>]*Text=""Alıcı hesapları →""[^>]*Clicked=""HesaplarTiklandi""[^>]*IsVisible=""\{Binding EditorMu\}""[^>]*Style=""\{StaticResource BtnLink\}""", xaml);
        var kod = Oku("AlislarPage.xaml.cs");
        Assert.Contains("Shell.Current.GoToAsync(AyarlarBolumIstegi.Rota(AyarlarBolumu.Kullanicilar))", kod);
        Assert.DoesNotContain("AliciSilTiklandi", kod);
        Assert.DoesNotContain("AliciHesapAlani", kod);
    }

    [Fact]
    public void Guvenlik_alani_yalniz_hesap_guvenligini_Yedek_ve_surum_alani_yedegi_tasir()
    {
        GorunumOrtami.Kur();
        var api = new SahteApi();
        var vm = new GuvenlikViewModel(new YeniAkisTests.Sahte(), new AuthViewModel(api) { AktifRol = Rol.Editor, GirisYapildi = true });
        var guvenlik = Etiketler(new Views.GuvenlikAlani(vm, new ContentPage()));
        Assert.Contains("Hesap güvenliği", guvenlik);
        Assert.DoesNotContain("Sürüm ve yedek", guvenlik);
        Assert.DoesNotContain(guvenlik, t => t.Contains("Yedek sunucuda", StringComparison.Ordinal));

        var yedek = new Views.YedekVeSurumAlani(vm, new ContentPage());
        Assert.DoesNotContain("Hesap güvenliği", Etiketler(yedek));
        Assert.Contains(Etiketler(yedek), t => t.Contains("Yedek sunucuda", StringComparison.Ordinal));
        Assert.Contains(yedek.GetVisualTreeDescendants().OfType<Button>().Select(b => b.Text), t => t is "Yedeği bilgisayara kaydet");
    }

    private static List<string> Etiketler(VisualElement alan)
        => alan.GetVisualTreeDescendants().OfType<Label>().Select(l => l.Text ?? "").ToList();
}
