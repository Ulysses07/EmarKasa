using System.Globalization;
using Kasa.App.Core;

namespace Kasa.App.Views;

public partial class HaftalikPage : ContentPage, Controls.IYenilenebilir
{
    /// <summary>Kabuğun "Yeniden dene"si ve bağlantının geri gelmesi (tasarım 2026-10-02 §3).</summary>
    public Task YenileAsync() => _vm.YukleAsync();

    private readonly HaftalikViewModel _vm;

    public HaftalikPage(HaftalikViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        // Seçilen hafta modelden gelir (HaftaSecCommand / GelecekHaftaSecCommand); sayfa ayrıntıyı açar ve seçimi sıfırlar ki aynı haftaya
        // yeniden dokunmak da açsın.
        vm.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName != nameof(HaftalikViewModel.SeciliHaftaTarihi) || vm.SeciliHaftaTarihi is not { } tarih)
                return;
            vm.SeciliHaftaTarihi = null;
            await Shell.Current.GoToAsync($"{HaftaAyrintisiPage.Rota}?{HaftaAyrintisiPage.TarihAnahtari}={tarih.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        };
    }

    /// <summary>Satıra dokunmak haftanın ayrıntısını açar (izleyici de görür).</summary>
    private void HaftaTiklandi(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is HaftalikSatir satir)
            _vm.HaftaSecCommand.Execute(satir);
    }

    private void GelecekHaftaTiklandi(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is DateOnly tarih)
            _vm.GelecekHaftaSecCommand.Execute(tarih);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.YukleAsync();
    }

    /// <summary>Başka ekrana geçince süren rapor isteği iptal edilir (sunucu hesabı da kesilir).</summary>
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.EkrandanAyril();
    }
}
