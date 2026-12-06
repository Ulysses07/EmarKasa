using Kasa.App.Core;
using Kasa.ApiClient;

namespace Kasa.App.Views;

public partial class AyarlarPage : ContentPage, Controls.IYenilenebilir, IQueryAttributable
{
    private readonly AyarlarViewModel _vm;
    private readonly GuvenlikViewModel _guvenlik;
    private readonly KasaEsikViewModel _esik;
    private readonly AliciHesaplariViewModel _alici;
    private readonly Controls.GorunurYapici _gorunur;
    private readonly AyarlarBolumIstegi _bolumIstegi = new();

    public AyarlarPage(AyarlarViewModel vm, GuvenlikViewModel guvenlik, KasaEsikViewModel esik, AliciHesaplariViewModel alici)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        _guvenlik = guvenlik;
        _esik = esik;
        _alici = alici;
        _gorunur = new Controls.GorunurYapici(AyarlarKaydirici);
        // Bölümler (D11): başlıklar XAML'de; kodla kurulan alanlar kendi bölümüne girer.
        GenelBolumu.Children.Add(KasaKontrolAlanlari.Esikler(esik));
        KullanicilarBolumu.Children.Add(new AliciHesaplariAlani(alici));
        KullanicilarBolumu.Children.Add(new GuvenlikAlani(guvenlik, this));
        // El ile güncelleme denetimi bu bölümde (menüdeki düğme yalnız yeni sürüm varken görünür).
        YedekBolumu.Children.Add(new YedekVeSurumAlani(guvenlik, this, () => (Shell.Current as AppShell)?.GuncellemeleriAcAsync() ?? Task.CompletedTask));
        vm.KanalHatalari.GosterIstendi += (_, _) => _gorunur.HatayaGit(KanalFormu, vm.KanalHatalari, KanalHataKutusu);
    }

    /// <summary>Alışlar'daki "Alıcı hesapları →" //ayarlar?Bolum=kullanicilar ile gelir: sayfa görünürse hemen, değilse görününce
    /// (veri yüklendikten sonra) bölüme kaydırılır.</summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (_bolumIstegi.Iste(query))
            BolumeGit();
    }

    private void BolumeGit()
    {
        if (_bolumIstegi.Tuket() is not { } bolum)
            return;
        View hedef = bolum switch
        {
            AyarlarBolumu.Kanallar => KanallarBolumu,
            AyarlarBolumu.Kullanicilar => KullanicilarBolumu,
            AyarlarBolumu.YedekVeSurum => YedekBolumu,
            _ => GenelBolumu,
        };
        _gorunur.Yap(hedef, KaydirmaHesabi.FormKaydirmasi);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _bolumIstegi.Gorunuyor = true;
        await YenileAsync();
        BolumeGit();
    }

    /// <summary>Kabuğun "Yeniden dene"si ve bağlantının geri gelmesi (tasarım 2026-10-02 §3): ayarlar, alıcı hesapları, güvenlik ve eşikler.</summary>
    public async Task YenileAsync()
    {
        await _vm.YukleAsync();
        await _alici.YukleAsync();
        await _guvenlik.YukleAsync();
        await _esik.YukleAsync();
    }

    protected override void OnDisappearing() { _bolumIstegi.Gorunuyor = false; _guvenlik.EkrandanAyril(); base.OnDisappearing(); }

    private async void KanalSilTiklandi(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: KanalDto kanal } dugme)
            await SilmeOnayi.GosterAsync(this, dugme, $"Kanal: {kanal.Ad}", () => _vm.KanalSilCommand.ExecuteAsync(kanal), SilmeOnayi.KanalSonucu);
    }
}
