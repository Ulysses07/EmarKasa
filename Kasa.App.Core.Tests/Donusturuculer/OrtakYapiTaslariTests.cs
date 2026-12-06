using System.Collections.ObjectModel;
using Kasa.ApiClient;
using Kasa.App.Controls;
using Kasa.App.Views;
using Microsoft.Maui;

namespace Kasa.App.Core.Tests;

/// <summary>UX taraması "Ortak yapı taşları" (T-01, T-05c, T-07a/e/f/g, AR-02): TakipUi ve ortak stillerin her takip sayfasında
/// aynı olan davranışı. Görünüm eşdeğerliği değil, sözleşme: boş durum tek bileşen, para alanı yer tutucusu, satır düğmesi adı,
/// düğme yükseklikleri, adsız alan kalmaması.</summary>
public class OrtakYapiTaslariTests
{
    public sealed record Satir(string Baslik, string Ozet);

    public sealed class Baglam
    {
        public ObservableCollection<Satir> Satirlar { get; } = [];
    }

    private static Style Stil(string anahtar) => (Style)Application.Current!.Resources[anahtar];

    [Fact]
    public void Bos_liste_ortak_BosDurum_bilesenini_gosterir()
    {
        GorunumOrtami.Kur();
        var liste = (Layout)TakipUi.Liste<Satir>(nameof(Baglam.Satirlar));
        liste.BindingContext = new Baglam();
        var bos = Assert.IsType<BosDurum>(BindableLayout.GetEmptyView(liste));
        Assert.Equal("Gösterilecek kayıt yok.", bos.Baslik);
    }

    [Fact]
    public void Para_girdisi_yer_tutucu_gosterir()
    {
        GorunumOrtami.Kur();
        Assert.Equal("0,00 ₺", TakipUi.Girdi("Tutar", para: true).Placeholder);
    }

    [Fact]
    public void Satir_dugmesi_aciklama_verilmezse_eylem_ve_satir_basligini_soyler()
    {
        GorunumOrtami.Kur();
        var baglam = new Baglam();
        baglam.Satirlar.Add(new Satir("Kira · Ödeme bekliyor", "Eylül"));
        var liste = (Layout)TakipUi.Liste<Satir>(nameof(Baglam.Satirlar), _ => Task.CompletedTask, "Öde");
        liste.BindingContext = baglam;
        var dugme = liste.GetVisualTreeDescendants().OfType<Button>().Single();
        Assert.Equal("Öde: Kira · Ödeme bekliyor", SemanticProperties.GetDescription(dugme));
    }

    [Fact]
    public void Satir_dugmesi_acik_aciklamayi_ezmez()
    {
        GorunumOrtami.Kur();
        var baglam = new Baglam();
        baglam.Satirlar.Add(new Satir("Kira", "Eylül"));
        var liste = (Layout)TakipUi.Liste<Satir>(nameof(Baglam.Satirlar), _ => Task.CompletedTask, "Öde", aciklama: s => $"Kirayı öde ({s.Ozet})");
        liste.BindingContext = baglam;
        var dugme = liste.GetVisualTreeDescendants().OfType<Button>().Single();
        Assert.Equal("Kirayı öde (Eylül)", SemanticProperties.GetDescription(dugme));
    }

    [Fact]
    public void Satir_dugmesi_eylem_metni_degisirse_aciklama_guncel_metni_kullanir()
    {
        GorunumOrtami.Kur();
        var baglam = new Baglam();
        baglam.Satirlar.Add(new Satir("Kira", "Eylül"));
        var liste = (Layout)TakipUi.Liste<Satir>(nameof(Baglam.Satirlar), _ => Task.CompletedTask, "Düzenle", actionText: s => "Şablonu düzenle");
        liste.BindingContext = baglam;
        var dugme = liste.GetVisualTreeDescendants().OfType<Button>().Single();
        Assert.Equal("Şablonu düzenle: Kira", SemanticProperties.GetDescription(dugme));
    }

    [Fact]
    public void Pay_satirinin_kanal_ve_tutar_alanlari_adlidir()
    {
        GorunumOrtami.Kur();
        var kanallar = new List<KanalDto> { new(1, "MEZAT", true, 0, 0) };
        var paylar = new ObservableCollection<TakipPayEditor> { new(kanallar) };
        var gorunum = (Layout)TakipUi.Paylar(paylar, () => { });
        var sayfa = new ContentPage { Content = gorunum };
        var secici = sayfa.GetVisualTreeDescendants().OfType<Picker>().Single();
        var tutar = sayfa.GetVisualTreeDescendants().OfType<ParaGirisi>().Single();
        Assert.Equal("Pay kanalı", SemanticProperties.GetDescription(secici));
        Assert.Equal("Pay tutarı", SemanticProperties.GetDescription(tutar));
        Assert.Equal("0,00 ₺", tutar.Placeholder);
    }

    [Fact]
    public void Baglanti_ve_kucuk_dugme_Windowsta_en_az_32_yuksek_ve_8_yatay_ic_bosluklu()
    {
        GorunumOrtami.Kur();
        foreach (var anahtar in new[] { "BtnLink", "BtnKucuk" })
        {
            var dugme = new Button { Style = Stil(anahtar) };
            Assert.True(dugme.HeightRequest >= 32, $"{anahtar} yüksekliği {dugme.HeightRequest}");
            Assert.True(dugme.Padding.Left >= 8 && dugme.Padding.Right >= 8, $"{anahtar} yatay iç boşluğu {dugme.Padding}");
        }
    }

    [Fact]
    public void Disari_aktar_sayfasi_1160_genislikte_ve_alanlari_adlidir()
    {
        GorunumOrtami.Kur();
        var api = new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] };
        var sayfa = new DisariAktarPage(new DisariAktarViewModel(new YeniAkisTests.Sahte(), api, new AuthViewModel(api) { AktifRol = Rol.Editor, GirisYapildi = true }));
        var kok = sayfa.GetVisualTreeDescendants().OfType<VerticalStackLayout>().First(l => l.MaximumWidthRequest > 0);
        Assert.Equal(1160, kok.MaximumWidthRequest);
        var girdiler = sayfa.GetVisualTreeDescendants().OfType<View>().Where(TakipUi.GirdiMi).ToList();
        Assert.Equal(4, girdiler.Count);
        Assert.All(girdiler, g => Assert.False(string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(g))));
    }

    [Fact]
    public void Hesap_guvenligi_sifre_alanlari_gorunur_etiketlidir()
    {
        GorunumOrtami.Kur();
        var api = new SahteApi();
        var vm = new GuvenlikViewModel(new YeniAkisTests.Sahte(), new AuthViewModel(api) { AktifRol = Rol.Editor, GirisYapildi = true });
        var alan = new GuvenlikAlani(vm, new ContentPage());
        var sifreler = alan.GetVisualTreeDescendants().OfType<Entry>().ToList();
        Assert.Equal(3, sifreler.Count);
        Assert.All(sifreler, e => Assert.Null(e.Placeholder));
        var etiketler = alan.GetVisualTreeDescendants().OfType<Label>().Select(l => l.Text).ToList();
        Assert.Contains("Mevcut şifre", etiketler);
        Assert.Contains(etiketler, t => t?.StartsWith("Yeni şifre, en az 12", StringComparison.Ordinal) == true);
        Assert.Contains("Yeni şifre tekrar", etiketler);
        Assert.All(sifreler, e => Assert.False(string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(e))));
    }
}
