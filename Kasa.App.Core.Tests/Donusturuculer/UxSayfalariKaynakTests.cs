using System.Text.RegularExpressions;

namespace Kasa.App.Core.Tests;

/// <summary>UX taraması, XAML sayfaları (docs: ux-tarama): MAUI'de görsel test yoktur; sayfaların kaynak yapısı sınanır. Davranış kuralları
/// (takip öncesi ay, dönem metni) görünüm modeli testlerindedir (AylikTakipOncesiTests, HaftalikDonemMetniTests).</summary>
public class UxSayfalariKaynakTests
{
    private static string Xaml(string sayfa) => GorunumOrtami.Oku("Views/" + sayfa);

    private static string Sablon(string xaml, string tur)
    {
        var m = Regex.Match(xaml, $@"<DataTemplate x:DataType=""{Regex.Escape(tur)}"">.*?</DataTemplate>", RegexOptions.Singleline);
        Assert.True(m.Success, $"{tur} şablonu bulunamadı.");
        return m.Value;
    }

    // ---- AY-04, AY-05, AY-03 ----

    [Fact]
    public void Aylik_ay_dugmelerinin_adi_simge_degil_Onceki_ve_Sonraki_ay()
    {
        var xaml = Xaml("AylikPage.xaml");
        Assert.Matches(@"Text=""‹""[^>]*SemanticProperties\.Description=""Önceki ay""", xaml);
        Assert.Matches(@"Text=""›""[^>]*SemanticProperties\.Description=""Sonraki ay""", xaml);
    }

    [Fact]
    public void Aylik_genel_ay_sonucu_kanal_satirlariyla_ayni_para_rengini_kullanir()
        => Assert.Matches(@"Text=""\{Binding GenelAySonucu, Converter=\{StaticResource ParaBicim\}\}""[^>]*TextColor=""\{Binding GenelAySonucu, Converter=\{StaticResource ParaRenk\}\}""",
            Regex.Replace(Xaml("AylikPage.xaml"), @"\s+", " "));

    [Fact]
    public void Aylik_takip_oncesi_ay_bos_durum_gosterir_ve_rapor_kartlari_gizlenir()
    {
        var xaml = Xaml("AylikPage.xaml");
        Assert.Matches(@"<ctl:BosDurum IsVisible=""\{Binding TakipOncesi\}""[^>]*Aciklama=""\{Binding TakipOncesiMetni\}""", Regex.Replace(xaml, @"\s+", " "));
        var kap = xaml.IndexOf("IsVisible=\"{Binding TakipOncesi, Converter={StaticResource TersIse}}\"", StringComparison.Ordinal);
        Assert.True(kap > 0, "Rapor kartlarını saran kap yok.");
        Assert.True(kap < xaml.IndexOf("IsVisible=\"{Binding VeriVar}\"", StringComparison.Ordinal));
        Assert.True(kap < xaml.IndexOf("x:Name=\"GiderTuruKarti\"", StringComparison.Ordinal));
    }

    // ---- T-07d: liste öğesi adları ----

    [Theory]
    [InlineData("AylikPage.xaml", "api:KanalAylikDto")]
    [InlineData("PanelPage.xaml", "core:KanalKasaSatiri")]
    [InlineData("IslemlerPage.xaml", "api:IslemDto")]
    public void Liste_ogesi_sablonu_kok_ogeye_ozel_ad_baglar(string sayfa, string tur)
        => Assert.Contains("<SemanticProperties.Description>", Sablon(Xaml(sayfa), tur));

    [Fact]
    public void Ayarlar_kanal_satiri_adli_ve_Duzenle_Sil_dugmeleri_kanala_ozel()
    {
        var sablon = Sablon(Xaml("AyarlarPage.xaml"), "api:KanalDto");
        Assert.Contains("SemanticProperties.Description=\"{Binding Ad, StringFormat='{0} kanalı'}\"", sablon);
        Assert.Contains("StringFormat='Düzenle: {0} kanalı'", sablon);
        Assert.Contains("StringFormat='Sil: {0} kanalı'", sablon);
    }

    [Fact]
    public void Islemler_eylem_dugmesi_islemi_adiyla_anar()
        => Assert.Contains("İşlem eylemleri: {0}, {1}", Sablon(Xaml("IslemlerPage.xaml"), "api:IslemDto"));

    // ---- YB-01 + HF-02: Haftalık satırı ----

    [Fact]
    public void Haftalik_satiri_odaklanabilir_dugme_yuzeyidir_ve_klavye_ile_acilir()
    {
        var xaml = Xaml("HaftalikPage.xaml");
        var sablon = Sablon(xaml, "core:HaftalikSatir");
        Assert.Contains("Style=\"{StaticResource SeffafDugme}\"", sablon);
        Assert.Contains("Command=\"{Binding BindingContext.HaftaSecCommand, Source={x:Reference Sayfa}}\"", sablon);
        Assert.Contains("CommandParameter=\"{Binding .}\"", sablon);
        Assert.Contains("SemanticProperties.Description=\"{Binding ErisilebilirAd}\"", sablon);
        Assert.Contains("InputTransparent=\"True\"", sablon);
        Assert.DoesNotContain("TapGestureRecognizer", xaml);
        Assert.DoesNotContain("void HaftaTiklandi", GorunumOrtami.Oku("Views/HaftalikPage.xaml.cs"));
    }

    [Fact]
    public void Haftalik_donem_tek_satir_metindir_ay_ve_yil_ayri_satirlar_yok()
    {
        var sablon = Sablon(Xaml("HaftalikPage.xaml"), "core:HaftalikSatir");
        Assert.Contains("Text=\"{Binding DonemMetni}\"", sablon);
        Assert.DoesNotContain("Donem.Ay", sablon);
        Assert.DoesNotContain("Donem.Start", sablon);
        Assert.DoesNotContain("FormattedString", sablon);
    }

    // ---- AL-02, AL-03, T-01: Alışlar ----

    [Fact]
    public void Alislar_karti_bütünüyle_dugme_yuzeyidir_ayri_Kaydi_ac_dugmesi_yok()
    {
        var xaml = Xaml("AlislarPage.xaml");
        var sablon = Sablon(xaml, "core:AlisSatiri");
        Assert.DoesNotContain("Kaydı aç", xaml);
        Assert.Contains("Style=\"{StaticResource SeffafDugme}\" Clicked=\"AlisAcTiklandi\" CommandParameter=\"{Binding .}\"", sablon);
        Assert.Contains("StringFormat=\"Alış: {0}, {1}, {2}\"", sablon);
        Assert.Contains("InputTransparent=\"True\"", sablon);
        Assert.DoesNotContain("<Button Text=", sablon);
    }

    [Fact]
    public void Alislar_kenar_boslugu_diger_sayfalarla_ayni_ve_onay_kutusu_dar()
    {
        var xaml = Xaml("AlislarPage.xaml");
        Assert.Contains("Padding=\"{OnIdiom Desktop='28,22', Default='16,14'}\"", xaml);
        Assert.Matches(@"<CheckBox IsChecked=""\{Binding SilinenBelgeleriGoster\}"" MinimumWidthRequest=""0""", xaml);
        Assert.Contains("<Button Text=\"Belgeleri göster\" Command=\"{Binding BelgeleriYukleCommand}\" Style=\"{StaticResource BtnSecondary}\" HorizontalOptions=\"Start\" />", xaml);
        Assert.Contains("<Button Text=\"Belge ekle\" Clicked=\"BelgeEkleTiklandi\" HorizontalOptions=\"Start\" />", xaml);
    }

    [Theory]
    [InlineData("AlislarPage.xaml", "Henüz alış yok")]
    [InlineData("AyarlarPage.xaml", "Kanal yok")]
    public void Bos_liste_ortak_BosDurum_bilesenini_kullanir(string sayfa, string baslik)
    {
        var xaml = Xaml(sayfa);
        Assert.Contains($"<ctl:BosDurum Baslik=\"{baslik}\"", xaml);
        Assert.DoesNotContain("LblEmptyTitle", xaml);
    }

    // ---- T-07b: adsız anahtar / onay kutusu ----

    [Theory]
    [InlineData("AlislarPage.xaml")]
    [InlineData("AyarlarPage.xaml")]
    [InlineData("AliciHesaplariAlani.xaml")]
    [InlineData("IslemlerPage.xaml")]
    public void Anahtar_ve_onay_kutulari_adlidir(string sayfa)
    {
        var elemanlar = Regex.Matches(Xaml(sayfa), @"<(Switch|CheckBox)\b[^>]*>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Assert.NotEmpty(elemanlar);
        Assert.All(elemanlar, e => Assert.Contains("SemanticProperties.Description=\"", e));
    }

    // ---- T-07c ----

    [Fact]
    public void Ilk_kesim_tarihi_secicisi_adli()
        => Assert.Contains("<ctl:FormAlani Baslik=\"İlk kesim tarihi\" Alan=\"DuzenIlkKesimTarihi\"", Xaml("IslemlerPage.xaml"));

    // ---- DP-02 ----

    [Fact]
    public void Islemler_kaydet_satiri_form_kaydiricisinin_altinda_sabittir()
    {
        var xaml = Xaml("IslemlerPage.xaml");
        var kaydirici = xaml.IndexOf("<ScrollView x:Name=\"FormKaydirici\"", StringComparison.Ordinal);
        var kaydiriciSonu = xaml.IndexOf("</ScrollView>", kaydirici, StringComparison.Ordinal);
        var kaydet = xaml.IndexOf("Command=\"{Binding KaydetCommand}\"", StringComparison.Ordinal);
        Assert.True(kaydirici > 0 && kaydet > kaydiriciSonu, "Kaydet düğmesi form kaydırıcısının içinde.");
        Assert.True(xaml.LastIndexOf("<Grid RowDefinitions=\"*,Auto\"", kaydirici, StringComparison.Ordinal) > 0, "Kaydırıcı ve sabit satır tek ızgarada değil.");
        Assert.True(xaml.IndexOf("Command=\"{Binding GideriAyriKaydetCommand}\"", StringComparison.Ordinal) > kaydiriciSonu, "Benzer kayıt uyarısı sabit alanda olmalı.");
    }
}
