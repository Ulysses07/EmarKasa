using Kasa.App.Core;
using Kasa.ApiClient;

namespace Kasa.App.Views;

public partial class IslemlerPage : ContentPage, Controls.IYenilenebilir, Controls.IKisayolHedefi
{
    /// <summary>Ctrl+N boş gider formuna döner (dar pencerede form bölmesi açılır), Ctrl+S açık formu kaydeder (gider ya da kanal geliri);
    /// yalnız editörde.</summary>
    public System.Windows.Input.ICommand? KisayolKomutu(Controls.Kisayol kisayol) => !_vm.EditorMu ? null : kisayol switch
    {
        Controls.Kisayol.Yeni => Controls.Kisayollar.Komut(async () =>
        {
            await _vm.YeniCommand.ExecuteAsync(null);
            IslemBolmeleri.IlkiAc();
        }),
        Controls.Kisayol.Kaydet => _vm.GelirFormuAcik ? _vm.GelenKaydetCommand : _vm.KaydetCommand,
        _ => null,
    };

    /// <summary>Kabuğun "Yeniden dene"si ve bağlantının geri gelmesi (tasarım 2026-10-02 §3).</summary>
    public Task YenileAsync() => _vm.YukleAsync();

    private readonly IslemlerViewModel _vm;

    // Rol ve oturum modelden gelir (OturumluViewModel): sayfa rolü ekrana atamaz.
    public IslemlerPage(IslemlerViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        var gorunur = new Controls.GorunurYapici(FormKaydirici);
        vm.Hatalar.GosterIstendi += (_, _) =>
        {
            IslemBolmeleri.IlkiAc();
            gorunur.HatayaGit(IslemFormu, vm.Hatalar, FormHataKutusu);
        };
        vm.BirakmaOnayi = ileti => DisplayAlertAsync(KaydedilmemisDegisiklik.Baslik, ileti, KaydedilmemisDegisiklik.Birak, KaydedilmemisDegisiklik.FormaDon);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.YukleAsync();
    }

    /// <summary>Satıra dokunmak düzenlemeyi açar (editör).</summary>
    private async void SatirTiklandi(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is IslemDto islem)
            await DuzenleAsync(islem);
    }

    /// <summary>"⋯": düzenle, sil ve (ekstreden gelen kayıtta) kaynak PDF.</summary>
    private async void EylemlerTiklandi(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: IslemDto islem } dugme || !_vm.EditorMu)
            return;
        var secenekler = new List<string> { "Düzenle", "Türünü değiştir", "Sil" };
        if (islem.EkstreKayitId is not null)
            secenekler.Add("Kaynak PDF");
        switch (await DisplayActionSheetAsync($"{islem.Cari} · {Bicim.Tl(islem.TutarTl)} ₺", "Vazgeç", null, [.. secenekler]))
        {
            case "Düzenle":
                await DuzenleAsync(islem);
                break;
            case "Türünü değiştir":
                await TuruDegistirAsync(islem);
                break;
            case "Sil":
                await SilmeOnayi.GosterAsync(this, dugme, $"{islem.Tarih:dd.MM.yyyy} · {islem.Cari} · {Bicim.Tl(islem.TutarTl)} ₺",
                    () => _vm.SilCommand.ExecuteAsync(islem));
                break;
            case "Kaynak PDF" when islem.EkstreKayitId is { } id:
                await Shell.Current.GoToAsync($"//ekstreaktar?KayitId={id}");
                break;
        }
    }

    /// <summary>Türü süzgeç seçicisi: seçim listeyi komutla yeniler. Görünüm modeli seçimi kendisi yazdığında (ör. kayıt sonrası) yinelenmez.</summary>
    private async void SuzgecTuruDegisti(object? sender, EventArgs e)
    {
        if (sender is Picker { SelectedItem: GiderTuruSecenegi secim } && secim != _vm.SeciliFiltreGiderTuru)
            await _vm.SecFiltreGiderTuruCommand.ExecuteAsync(secim);
    }

    /// <summary>"Türünü değiştir": seçenek listesi açılır; yalnız türü yazar (tutar, kanal ve tarih değişmez), ekstreden ya da krediden gelen
    /// kayıtta da çalışır. Ad listesi görünüm modelindeki tek listeden gelir.</summary>
    private async Task TuruDegistirAsync(IslemDto islem)
    {
        if (!_vm.EditorMu)
            return;
        var secenekler = GiderTuruSecimi.Secenekler;
        var ad = await DisplayActionSheetAsync($"Gider türü · {islem.Cari}", "Vazgeç", null, [.. secenekler.Select(s => s.Ad)]);
        if (secenekler.FirstOrDefault(s => s.Ad == ad) is { } secim)
            await _vm.GiderTuruDegistirCommand.ExecuteAsync(new GiderTuruDegisimi(islem, secim));
    }

    /// <summary>Dönem gelirini sil (docs/specs/2026-11-30-kanal-geliri-silme.md): tek pencere uyarır ve gerekçe ister. Silinecek satır
    /// pencere açılmadan alınır; pencere açıkken dönem ya da kanal değişirse silinmez.</summary>
    private async void GelenSilTiklandi(object? sender, EventArgs e)
    {
        if (sender is not Button dugme || _vm.GelenSilinecekler is not { } satirlar || _vm.GelenDonem is not { } donem)
            return;
        var gelir = satirlar[0];
        var ne = gelir.EskiYinelenenGrup
            ? $"{satirlar.Count} eski gelir kaydı (toplam {Bicim.Tl(satirlar.Sum(s => s.TutarTl))} ₺) birlikte silinecek."
            : $"{Bicim.Tl(gelir.TutarTl)} ₺ dönem geliri silinecek.";
        dugme.IsEnabled = false;
        try
        {
            await _vm.GerekceyleAsync(() => DisplayPromptAsync("Dönem gelirini sil",
                $"{gelir.Kanal} · {donem.Start:dd.MM.yyyy}–{donem.End:dd.MM.yyyy}: {ne} Bu işlem geri alınamaz. Silme nedenini yazın.",
                "Sil", "Vazgeç", maxLength: 1000), (gerekce, oturum) => _vm.GelenSilAsync(satirlar, gerekce, oturum));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Dönem geliri silinemedi: {ex}"); }
        finally { dugme.IsEnabled = true; }
    }

    private async Task DuzenleAsync(IslemDto islem)
    {
        if (!_vm.EditorMu || !_vm.DuzenlemeyeGecCommand.CanExecute(islem))
            return;
        await _vm.DuzenlemeyeGecCommand.ExecuteAsync(islem);
        if (_vm.EditorMu && _vm.DuzenId == islem.Id)
            IslemBolmeleri.IlkiAc();
    }
}
