namespace Kasa.App.Core.Tests;

/// <summary>Görev 14-19 incelemesinden kalan küçük düzeltmeler: MAUI'ye bağlı (Windows) sayfa kodu kaynak düzeyinde denetlenir
/// (<see cref="GorunurYapiciTests"/> ve <see cref="MauiKayitTutarliligiTests"/> ile aynı yaklaşım — bu dosyalar test projesinde
/// derlenir, ama "Forma dön" sonrası gerçek bir ScrollView kaydırmasını beklemek testi platform işleyicisi olmadan asılı
/// bırakabilir).</summary>
public class TakipSayfalariKaynakDenetimiTests
{
    /// <summary>Krediler'de listeden bir satıra tıklayınca "Forma dön" (onay penceresinde) seçilirse Secili değişmez; bu durumda
    /// özet kartına kaydırma yapılmamalı. Kaydırma yalnız seçim gerçekten bu satıra geçtiyse (vm.Secili?.Id == s.Veri.Id)
    /// yapılmalı (ortak GorunurYapici ile; İZ-03).</summary>
    [Fact]
    public void Krediler_satir_seciminde_kaydirma_yalniz_secim_gercekten_degisirse_yapilir()
    {
        var kod = GorunumOrtami.Oku("Views/KrediTakipPage.cs");
        Assert.Matches(
            @"async s =>\s*\{\s*await vm\.SecCommand\.ExecuteAsync\(s\);\s*(?://[^\n]*\n\s*)+if \(vm\.Secili\?\.Id == s\.Veri\.Id\)\s*\n\s*Gorunur\.Yap\(ozet, KaydirmaHesabi\.FormKaydirmasi\);\s*\}",
            kod);
    }

    /// <summary>Aylık giderlerde ödeme onayı onay kutusunun alan adı boş olmamalı (ekran okuyucu hata varken alanın adını
    /// okuyabilsin); "Ödeme onayı" olmalı.</summary>
    [Fact]
    public void AylikGiderler_odeme_onayi_alan_adi_bos_degil()
    {
        var kod = GorunumOrtami.Oku("Views/AylikGiderPage.cs");
        Assert.DoesNotContain("Alan(\"\", Onay(", kod);
        Assert.Contains("Alan(\"Ödeme onayı\", Onay(\"Ödeme yapıldı, tutar ve kanal payları doğru.\", nameof(vm.OdemeOnay)), o, nameof(vm.OdemeOnay))", kod);
    }

    /// <summary>Y-1: ödeme kaydı ya da iptalinden sonra başarı iletisi (sayfa başında; ayın güncellenen satırı hemen altında)
    /// görünür yere kaydırılır (davranış AylikGiderFormuTests.Odeme_kaydi_ve_iptali_sonucu_gosterme_istegi_yayar).</summary>
    [Fact]
    public void AylikGiderler_odeme_sonucu_gorunur_yere_kaydirilir()
    {
        var kod = GorunumOrtami.Oku("Views/AylikGiderPage.cs");
        Assert.Contains("vm.OdemeSonucuGosterIstendi += (_, _) => Gorunur.Yap(MesajSatiri, KaydirmaHesabi.FormKaydirmasi);", kod);
    }

    /// <summary>AG-04: gecikmiş aylık gider satırının başlığı (ve tutarı) liste içinde kırmızı yazılır (TakipUi.Liste olumsuz kancası);
    /// satır metni zaten "N gün gecikti" der (AylikGiderGecikmeTests).</summary>
    [Fact]
    public void AylikGiderler_geciken_satir_kirmizi_yazilir()
    {
        var kod = GorunumOrtami.Oku("Views/AylikGiderPage.cs");
        Assert.Contains("olumsuz: s => s.Gecikti", kod);
    }

    /// <summary>Y-3: Kasalar'daki "Kart ve kredi takibi" bölümünün gün düğmeleri de eski veride bölümün gövdesiyle birlikte soluk.</summary>
    [Fact]
    public void Kasalar_takip_bolumunun_gun_secimi_eski_veride_soluk()
    {
        var kod = GorunumOrtami.Oku("Views/PanelPage.xaml.cs");
        Assert.Contains("secim.Triggers.Add(TakipUi.EskiVeriSolugu(secim.GetType()));", kod);
    }
}
