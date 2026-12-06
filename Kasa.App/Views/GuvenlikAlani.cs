using Kasa.App.Core;

namespace Kasa.App.Views;

/// <summary>Ayarlar > Kullanıcılar: "Hesap güvenliği" (kendi şifresi ve kurtarma kodu). Sürüm, yedek ve yerel yedek:
/// <see cref="YedekVeSurumAlani"/> (Ayarlar > Yedek ve sürüm; D11).</summary>
public sealed class GuvenlikAlani : ContentView
{
    public GuvenlikAlani(GuvenlikViewModel vm, Page sayfa)
    {
        BindingContext = vm;
        var stack = new VerticalStackLayout { Spacing = 12 };
        stack.Add(GuvenlikYardimcilari.Baslik("Hesap güvenliği"));
        stack.Add(GuvenlikYardimcilari.Yazi("Şifre değişince yeniden giriş yaparsınız ve kurtarma kodu geçersiz olur."));
        // Görünür etiket her zaman alanın üstündedir (yer tutucu yazmaya başlayınca kaybolurdu); erişilebilir ad girişte (TakipUi.Alan).
        stack.Add(TakipUi.Alan("Mevcut şifre", GuvenlikYardimcilari.Girdi(nameof(vm.MevcutSifre))));
        var yeni = GuvenlikYardimcilari.Girdi(nameof(vm.YeniSifre));
        var tekrar = GuvenlikYardimcilari.Girdi(nameof(vm.YeniSifreTekrar));
        stack.Add(TakipUi.Alan("Yeni şifre, en az 12 karakter", yeni));
        stack.Add(TakipUi.Alan("Yeni şifre tekrar", tekrar));
        stack.Add(GuvenlikYardimcilari.SifreyiGoster(nameof(vm.YeniSifreyiGoster), yeni, tekrar));
        // Düğmeler yan yana ve içerik genişliğinde (sadeleştirme §8); boş etiketler yer tutmaz.
        stack.Add(TakipUi.DugmeSatiri(GuvenlikYardimcilari.Dugme("Şifremi değiştir", nameof(vm.SifreDegistirCommand)),
            GuvenlikYardimcilari.Dugme("Kurtarma kodu oluştur", nameof(vm.KurtarmaKoduOlusturCommand))));
        var kod = new Label { Style = (Style)Application.Current!.Resources["LblKurtarmaKodu"] };
        kod.SetBinding(Label.TextProperty, nameof(vm.KurtarmaKodu));
        kod.SetBinding(IsVisibleProperty, nameof(vm.KurtarmaKodu), converter: new Converters.DoluIseConverter());
        stack.Add(kod);
        var kopyala = new Button { Text = "Kurtarma kodunu kopyala", HorizontalOptions = LayoutOptions.Start };
        kopyala.SetBinding(IsVisibleProperty, nameof(vm.KurtarmaKodu), converter: new Converters.DoluIseConverter());
        kopyala.Clicked += async (_, _) => { if (!string.IsNullOrEmpty(vm.KurtarmaKodu)) await Clipboard.Default.SetTextAsync(vm.KurtarmaKodu); };
        stack.Add(kopyala);
        var mesaj = GuvenlikYardimcilari.Yazi("");
        mesaj.SetBinding(Label.TextProperty, nameof(vm.Mesaj));
        mesaj.SetBinding(IsVisibleProperty, nameof(vm.Mesaj), converter: new Converters.DoluIseConverter());
        stack.Add(mesaj);
        var hata = new Label { Style = (Style)Application.Current!.Resources["LblTakipHata"] };
        hata.SetBinding(Label.TextProperty, nameof(vm.Hata));
        hata.SetBinding(IsVisibleProperty, nameof(vm.Hata), converter: new Converters.DoluIseConverter());
        stack.Add(hata);
        Content = new Border { Style = (Style)Application.Current!.Resources["CardForm"], Content = stack };
    }
}

/// <summary>Ayarlar > Yedek ve sürüm (D11): sürüm ve güncelleme, sunucu yedeğini indirme, yerel yedek. Başlığı sayfa koyar.</summary>
public sealed class YedekVeSurumAlani : ContentView
{
    /// <param name="guncellemeleriAc">"Uygulama güncellemeleri" düğmesi (kabuğun güncelleme penceresi); verilmezse düğme yoktur.</param>
    public YedekVeSurumAlani(GuvenlikViewModel vm, Page sayfa, Func<Task>? guncellemeleriAc = null)
    {
        BindingContext = vm;
        var stack = new VerticalStackLayout { Spacing = 12 };
        var surum = GuvenlikYardimcilari.Yazi("");
        surum.SetBinding(Label.TextProperty, nameof(vm.SurumBilgisi));
        stack.Add(surum);
        var indir = new Button();
        indir.SetBinding(Button.TextProperty, nameof(vm.IndirmeMetni));
        indir.SetBinding(IsVisibleProperty, nameof(vm.IndirmeAdresi), converter: new Converters.DoluIseConverter());
        indir.Clicked += async (_, _) => { if (vm.IndirmeAdresi is { } adres) await Launcher.Default.OpenAsync(adres); };
        // El ile güncelleme denetimi burada; menüdeki düğme yalnız yeni sürüm bulununca görünür.
        stack.Add(guncellemeleriAc is null ? TakipUi.DugmeSatiri(indir) : TakipUi.DugmeSatiri(TakipUi.Tikla("Uygulama güncellemeleri", guncellemeleriAc), indir));
        var yedek = GuvenlikYardimcilari.Yazi("");
        yedek.SetBinding(Label.TextProperty, nameof(vm.YedekBilgisi));
        stack.Add(yedek);
        // Sunucunun yedek hatası ya da rotasyon uyarısı (silinemeyen eski yedek) ayrı ve kırmızı gösterilir.
        var yedekUyarisi = new Label { Style = (Style)Application.Current!.Resources["LblError"] };
        yedekUyarisi.SetBinding(Label.TextProperty, nameof(vm.YedekUyarisi));
        yedekUyarisi.SetBinding(IsVisibleProperty, nameof(vm.YedekUyarisi), converter: new Converters.DoluIseConverter());
        stack.Add(yedekUyarisi);
        var yedekDugmesi = new Button { Text = OperatingSystem.IsIOS() ? "Yedeği Dosyalar'a kaydet" : "Yedeği bilgisayara kaydet", HorizontalOptions = LayoutOptions.Start };
        yedekDugmesi.Clicked += async (_, _) => { if (vm.Mesgul) return; await DosyaIslemleri.IndirVeKaydetAsync(sayfa, vm.YedekIndirAsync); };
        yedekDugmesi.SetBinding(IsEnabledProperty, nameof(vm.YedekIndiriliyor), converter: new Converters.TersIseConverter());
        stack.Add(yedekDugmesi);
        var yedekSuruyor = GuvenlikYardimcilari.Yazi("Yedek sunucuda hazırlanıp indiriliyor. Büyük veritabanında birkaç dakika sürebilir.");
        yedekSuruyor.SetBinding(IsVisibleProperty, nameof(vm.YedekIndiriliyor));
        stack.Add(yedekSuruyor);
        var yedekIptal = new Button { Text = "Yedek indirmeyi iptal et", HorizontalOptions = LayoutOptions.Start };
        yedekIptal.SetBinding(Button.CommandProperty, nameof(vm.YedekIptalCommand));
        yedekIptal.SetBinding(IsVisibleProperty, nameof(vm.YedekIndiriliyor));
        stack.Add(yedekIptal);
        if (vm.YerelYedekVar)
            YerelYedekBolumu(stack, vm, sayfa);
        var mesaj = GuvenlikYardimcilari.Yazi("");
        mesaj.SetBinding(Label.TextProperty, nameof(vm.YedekMesaji));
        mesaj.SetBinding(IsVisibleProperty, nameof(vm.YedekMesaji), converter: new Converters.DoluIseConverter());
        stack.Add(mesaj);
        var hata = new Label { Style = (Style)Application.Current!.Resources["LblTakipHata"] };
        hata.SetBinding(Label.TextProperty, nameof(vm.YedekHatasi));
        hata.SetBinding(IsVisibleProperty, nameof(vm.YedekHatasi), converter: new Converters.DoluIseConverter());
        stack.Add(hata);
        Content = new Border { Style = (Style)Application.Current!.Resources["CardForm"], Content = stack };
    }
    /// <summary>"Yerel yedek": günlük kendiliğinden indirme anahtarı, son durum, klasör ve klasörü açma düğmesi. Servis olayı arka
    /// iş parçacığından gelebilir; görünüm modeli ana iş parçacığında güncellenir. Olay, görünüm sayfada olduğu sürece dinlenir.</summary>
    private void YerelYedekBolumu(VerticalStackLayout stack, GuvenlikViewModel vm, Page sayfa)
    {
        stack.Add(GuvenlikYardimcilari.Baslik("Yerel yedek"));
        stack.Add(TakipUi.Onay("Her gün bu bilgisayara kendiliğinden al", nameof(vm.YerelYedekAcik)));
        var bilgi = GuvenlikYardimcilari.Yazi("");
        bilgi.SetBinding(Label.TextProperty, nameof(vm.YerelYedekBilgisi));
        stack.Add(bilgi);
        stack.Add(GuvenlikYardimcilari.Yazi("Klasör: " + vm.YerelYedekKlasoru));
        var ac = new Button { Text = "Klasörü aç", HorizontalOptions = LayoutOptions.Start };
        ac.Clicked += async (_, _) =>
        {
            try
            {
                KlasoruAc(vm.YerelYedekKlasoru);
            }
            catch (Exception ex)
            {
                await sayfa.DisplayAlertAsync("Klasör açılamadı", ex.Message, "Tamam");
            }
        };
        stack.Add(ac);
        var yerelHata = new Label { Style = (Style)Application.Current!.Resources["LblError"] };
        yerelHata.SetBinding(Label.TextProperty, nameof(vm.YerelYedekHatasi));
        yerelHata.SetBinding(IsVisibleProperty, nameof(vm.YerelYedekHatasi), converter: new Converters.DoluIseConverter());
        stack.Add(yerelHata);
        EventHandler isleyici = (_, _) => MainThread.BeginInvokeOnMainThread(vm.YerelYedekGuncelle);
        Loaded += (_, _) => vm.YerelYedekDegisti += isleyici;
        Unloaded += (_, _) => vm.YerelYedekDegisti -= isleyici;
    }

    private static void KlasoruAc(string klasor)
    {
#if WINDOWS
        Directory.CreateDirectory(klasor);
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{klasor}\"") { UseShellExecute = true });
#endif
    }
}

/// <summary>Güvenlik ve yedek alanlarının ortak yapı taşları.</summary>
internal static class GuvenlikYardimcilari
{
    internal static Label Baslik(string text) => new() { Text = text, Style = (Style)Application.Current!.Resources["LblSection"] };
    internal static Label Yazi(string text) => new() { Text = text, Style = (Style)Application.Current!.Resources["LblTakipMetin"] };
    internal static Entry Girdi(string property) { var e = new Entry { IsPassword = true }; e.SetBinding(Entry.TextProperty, property); return e; }
    /// <summary>Yazım hatasını görmek için yalnız yeni şifre alanlarını açan kutu; mevcut şifre maskeli kalır. Durum görünüm
    /// modelindedir (<see cref="GuvenlikViewModel.YeniSifreyiGoster"/>): başarıda, ekrandan ayrılınca ve oturum sonunda kapanır.</summary>
    internal static View SifreyiGoster(string ozellik, params Entry[] alanlar)
    {
        foreach (var alan in alanlar)
            alan.SetBinding(Entry.IsPasswordProperty, ozellik, converter: new Converters.TersIseConverter());
        // Sayfaların onay kutusuyla aynı (etiket kutunun hemen yanında).
        return TakipUi.Onay("Yeni şifreyi göster", ozellik);
    }
    internal static Button Dugme(string text, string command) { var b = new Button { Text = text, HorizontalOptions = LayoutOptions.Start }; b.SetBinding(Button.CommandProperty, command); return b; }
}
