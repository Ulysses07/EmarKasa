using Kasa.App.Core;

namespace Kasa.App.Views;

public partial class PanelPage : ContentPage, Controls.IYenilenebilir
{
    /// <summary>Kabuğun "Yeniden dene"si ve bağlantının geri gelmesi (tasarım 2026-10-02 §3).</summary>
    public Task YenileAsync() => _vm.YukleAsync();

    private readonly PanelViewModel _vm;

    /// <summary>Kasalar yalnız özettir: genel kasa, kanal bakiyeleri, kart ve kredi takibi, çekler. Kasa kontrolü (sayım
    /// karşılaştırması, alt limit uyarıları, hareket dökümü) ayrı sayfadır (docs/specs/2026-11-26-slop-temizligi.md §8).</summary>
    public PanelPage(PanelViewModel vm, TakipOzetViewModel takip, CekOzetViewModel cekler)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        // Alt bölümler her başarılı panel yüklemesinden sonra yenilenir; panelin ve kendi yüklemelerinin hatası son verilerini
        // silmez, kanal satırlarındaki kart borçları da kalır (PanelViewModel.AltBolumleriBagla; tasarım 2026-10-02 §3).
        _vm.AltBolumleriBagla(takip, cekler);
        // Önümüzdeki 7 / 30 gün: seçili durumu olan çip (sadeleştirme §8); seçim düğmeleri iki ayrı düğme değil.
        var gunler = new System.Collections.ObjectModel.ObservableCollection<SecimCipi> { new("7 gün") { Secili = _vm.TakipGunu == 7 }, new("30 gün") { Secili = _vm.TakipGunu != 7 } };
        var secim = new Controls.CipGrubu { CipKenari = new Thickness(0, 0, 8, 0) };
        BindableLayout.SetItemsSource(secim, gunler);
        secim.SecCommand = new Command<SecimCipi>(async c =>
        {
            foreach (var g in gunler)
                g.Secili = ReferenceEquals(g, c);
            var gun = ReferenceEquals(c, gunler[0]) ? 7 : 30;
            takip.Gun = gun;
            _vm.TakipGunu = gun;
            await takip.YukleAsync();
        });
        // Y-3: gün düğmeleri de bölümün eski verisiyle birlikte soluk (bağlam kart üzerinden takip özeti).
        secim.Triggers.Add(TakipUi.EskiVeriSolugu(secim.GetType()));
        // KS-03: gösterge yalnız meşgulken, hata yalnız doluyken görünür; ikisi de boşken yer kaplamaz (87 px boşluk).
        var (yukle, hata) = TakipUi.MesgulVeHata(nameof(takip.Mesgul), nameof(takip.Hata));
        var icerik = new VerticalStackLayout { Spacing = 12 };
        icerik.Add(TakipUi.Bagli(nameof(takip.Ozet)));
        icerik.Add(TakipUi.Bagli(nameof(takip.BelirsizBorcOzeti)));
        icerik.Add(TakipUi.Liste<TakipOlaySatiri>(nameof(takip.GorunenOlaylar)));
        icerik.Add(KisaListeDugmesi(takip));
        TakipUi.SonVeriGovdesi(icerik);   // son veri görünür, eski veride panel kartları gibi soluk
        var kart = TakipUi.Kart("Kart ve kredi takibi",
            secim, yukle, hata, icerik,
            TakipUi.DugmeSatiri(TakipUi.Tikla("Kartlar", () => Shell.Current.GoToAsync("//kartlar")), TakipUi.Tikla("Krediler", () => Shell.Current.GoToAsync("//krediler"))));
        kart.BindingContext = takip;
        PanelAlani.Add(kart);
        PanelAlani.Add(CekKutusu(cekler));
    }

    /// <summary>Yaklaşan ödemeler ilk 5 satırla sınırlıdır: "Tümünü göster (N)" listeyi açar, "Daha az göster" kapatır (KS-01). Sınırı
    /// aşmayan listede görünmez.</summary>
    private static Button KisaListeDugmesi(TakipOzetViewModel takip)
    {
        var dugme = new Button { HorizontalOptions = LayoutOptions.Start, Style = (Style)Application.Current!.Resources["BtnSecondary"], Command = takip.KisaListeDegistirCommand };
        dugme.SetBinding(Button.TextProperty, nameof(takip.KisaListeDugmesiMetni));
        dugme.SetBinding(IsVisibleProperty, nameof(takip.KisaListeDugmesiVar));
        return dugme;
    }

    /// <summary>Kanal bakiyeleri kartındaki "Kasa kontrolü": gezinme hatası günlüğe yazılır (async void işleyiciden istisna çıkmaz).</summary>
    private async void KasaKontroluTiklandi(object? sender, EventArgs e)
    {
        try
        { await Shell.Current.GoToAsync("//" + MenuModeli.Rota(Bolum.KasaKontrolu)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Kasa kontrolü açılamadı: {ex}"); }
    }

    /// <summary>Çekler kutusu (docs/specs/2026-10-01-cekler.md "Panel"): önce verilen, sonra alınan satırları; satıra tıklayınca Çekler
    /// sayfası o süzgeçle açılır. Metni boş satır (eski sunucu) görünmez.</summary>
    private static View CekKutusu(CekOzetViewModel cekler)
    {
        var satirlar = new VerticalStackLayout { Spacing = 8 };
        foreach (var (yol, suzgec) in new[]
        {
            (nameof(cekler.Verilen30Metni), CekHazirSuzgec.Verilen30), (nameof(cekler.VerilenGecmisMetni), CekHazirSuzgec.VerilenVadesiGecmis),
            (nameof(cekler.VerilenPortfoyMetni), CekHazirSuzgec.VerilenPortfoy),
            (nameof(cekler.Alinan30Metni), CekHazirSuzgec.Alinan30), (nameof(cekler.GecmisMetni), CekHazirSuzgec.VadesiGecmis),
        })
        {
            var satir = new Button { HorizontalOptions = LayoutOptions.Start, Style = (Style)Application.Current!.Resources["BtnSecondary"] };
            satir.SetBinding(Button.TextProperty, yol);
            satir.SetBinding(IsVisibleProperty, yol, converter: new Converters.DoluIseConverter());
            satir.Clicked += async (_, _) => await Shell.Current.GoToAsync($"//cekler?Suzgec={suzgec}");
            satirlar.Add(satir);
        }
        TakipUi.SonVeriGovdesi(satirlar);
        var kutu = TakipUi.Kart("Çekler", TakipUi.Metin("Teminat çekleri bu toplamlara girmez."), TakipUi.BagliHata(nameof(cekler.Hata)), satirlar,
            TakipUi.Tikla("Çekler", () => Shell.Current.GoToAsync("//cekler")));
        kutu.BindingContext = cekler;
        return kutu;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.YukleAsync();
    }

    /// <summary>Başka ekrana geçince süren ana sayfa isteği iptal edilir (sunucu hesabı da kesilir).</summary>
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.EkrandanAyril();
    }
}
