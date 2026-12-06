using Kasa.App.Core;
using Kasa.ApiClient;

namespace Kasa.App.Views;

public partial class AlislarPage : ContentPage, Controls.IYenilenebilir, IQueryAttributable, Controls.IKisayolHedefi
{
    /// <summary>Ctrl+N "+ Yeni alış" ile aynıdır; Ctrl+S yalnız alış formu düzenlenebilirken kaydeder.</summary>
    public System.Windows.Input.ICommand? KisayolKomutu(Controls.Kisayol kisayol) => kisayol switch
    {
        Controls.Kisayol.Yeni => Controls.Kisayollar.Komut(YeniAlisAsync),
        Controls.Kisayol.Kaydet when _vm.Duzenlenebilir => _vm.KaydetCommand,
        _ => null,
    };

    /// <summary>Kabuğun "Yeniden dene"si ve bağlantının geri gelmesi (tasarım 2026-10-02 §3).</summary>
    public Task YenileAsync() => _vm.YukleAsync();

    private readonly AlislarViewModel _vm;
    private int? _istenenAlisId;
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue("AlisId", out var value) || !int.TryParse(value.ToString(), out var id))
            return;
        _istenenAlisId = id;
        if (_vm.VeriHazir)
        {
            _vm.IdIleSec(id);
            if (_vm.Secili?.Id == id)
                AlisBolmeleri.IkinciyiAc();
            _istenenAlisId = null;
        }
    }
    // Oturum değişimini ve rolü model kendisi alır (AlislarViewModel : OturumluViewModel; appcore-10): sayfa ayrıca abone olmaz,
    // rolü ekrana atamaz.
    public AlislarPage(AlislarViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        var gorunur = new Controls.GorunurYapici(DetayKaydirici);
        vm.Hatalar.GosterIstendi += (_, _) =>
        {
            AlisBolmeleri.IkinciyiAc();
            gorunur.HatayaGit(AlisFormu, vm.Hatalar, FormHataKutusu);
        };
        vm.BirakmaOnayi = ileti => DisplayAlertAsync(KaydedilmemisDegisiklik.Baslik, ileti, KaydedilmemisDegisiklik.Birak, KaydedilmemisDegisiklik.FormaDon);
    }
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_vm.VeriHazir)
            await _vm.YukleAsync();
        if (_istenenAlisId is { } id && _vm.VeriHazir)
        {
            _vm.IdIleSec(id);
            if (_vm.Secili?.Id == id)
                AlisBolmeleri.IkinciyiAc();
            _istenenAlisId = null;
        }
    }
    private async void HesaplarTiklandi(object? sender, EventArgs e)
    {
        _vm.HesaplariAcKapatCommand.Execute(null);
        if (_vm.HesaplarAcik)
        {
            AlisBolmeleri.IkinciyiAc();
            await Task.Yield();
            await DetayKaydirici.ScrollToAsync(AliciHesapAlani, ScrollToPosition.Start, true);
        }
    }
    private async void YeniAlisTiklandi(object? sender, EventArgs e) => await YeniAlisAsync();
    private async Task YeniAlisAsync()
    {
        if (!_vm.YeniCommand.CanExecute(null))
            return;
        await _vm.YeniCommand.ExecuteAsync(null);
        AlisBolmeleri.IkinciyiAc();
    }
    private async void AlisAcTiklandi(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: AlisSatiri alis } || !_vm.SecCommand.CanExecute(alis))
            return;
        await _vm.SecCommand.ExecuteAsync(alis);
        if (_vm.Secili?.Id == alis.Veri.Id)
            AlisBolmeleri.IkinciyiAc();
    }
    private async void DegisiklikleriBirakTiklandi(object? sender, EventArgs e)
    {
        if (await DisplayAlertAsync("Değişiklikleri bırak", "Kaydedilmemiş alış değişiklikleri silinecek. Devam edilsin mi?",
            KaydedilmemisDegisiklik.Birak, KaydedilmemisDegisiklik.FormaDon))
            _vm.DegisiklikleriBirakCommand.Execute(null);
    }
    private async void OdemeIptalTiklandi(object? sender, EventArgs e)
    {
        if (await DisplayAlertAsync("Ödemeyi iptal et",
            "Ödeme ve bağlı gider kaldırılacak; gerekçe işlem geçmişinde kalacak. Gerçekte yapılmış ödeme için bu işlemi kullanmayın. Devam edilsin mi?",
            "Ödemeyi iptal et", "Vazgeç"))
            await _vm.OdemeIptalAsync();
    }
    /// <summary>Yanlış girilen alış silinir (docs/specs/2026-11-30-alis-silme.md): tek pencere hem uyarır hem gerekçe ister. Alış pencere
    /// açılmadan yakalanır: pencere açıkken bildirim başka alışı açarsa uyarıda adı geçmeyen alış silinmez (model denetler). Boş
    /// gerekçe modele gider ve "Silme nedenini yazın." gösterilir.</summary>
    private async void AlisSilTiklandi(object? sender, EventArgs e)
    {
        if (_vm.Secili is not { } alis || _vm.Mesgul || sender is not Button dugme)
            return;
        dugme.IsEnabled = false;
        try
        {
            await _vm.GerekceyleAsync(() => DisplayPromptAsync("Alışı sil",
                $"{alis.Tedarikci} ({alis.Tarih:dd.MM.yyyy}): alış, kalemleri ve belgeleri silinecek. Bu işlem geri alınamaz. Silme nedenini yazın.",
                "Sil", "Vazgeç", placeholder: "Gerekçe", maxLength: 2000), (gerekce, oturum) => _vm.SilAsync(alis, gerekce, oturum), bosGerekceGecerli: true);
        }
        finally { dugme.IsEnabled = true; }
    }
    /// <summary>Alıcı hesabı silinir: tek pencere hem uyarır hem gerekçe ister. Hesap satırdan, pencere açılmadan yakalanır; boş
    /// gerekçe modele gider ve "Silme nedenini yazın." gösterilir.</summary>
    private async void AliciSilTiklandi(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: AliciDto alici } dugme || _vm.Mesgul)
            return;
        dugme.IsEnabled = false;
        try
        {
            await _vm.GerekceyleAsync(() => DisplayPromptAsync("Alıcı hesabını sil",
                $"{alici.Ad} ({alici.Kullanici}): alıcı hesabı silinecek; açık oturumu kapanır. Bu işlem geri alınamaz. Silme nedenini yazın.",
                "Sil", "Vazgeç", placeholder: "Gerekçe", maxLength: 2000), (gerekce, oturum) => _vm.AliciSilAsync(alici, gerekce, oturum), bosGerekceGecerli: true);
        }
        finally { dugme.IsEnabled = true; }
    }
    private async void KartAcTiklandi(object? sender, EventArgs e)
    {
        if (_vm.EditorMu && sender is Button { CommandParameter: AlisOdemeSatiri { Veri.KrediKartiId: { } id } })
            await Shell.Current.GoToAsync($"//kartlar?KartId={id}");
    }
    // İçerik türü, 10 MB sınırı ve oturum/seçim koruması AlislarViewModel.BelgeEkleAsync'tedir (maui-8); sayfa yalnız dosya
    // seçiciyi açar ve dönen uyarıyı gösterir.
    private async void BelgeEkleTiklandi(object? sender, EventArgs e)
    {
        var uyari = await _vm.BelgeEkleAsync(BelgeSecAsync, (BelgeOdemesi.SelectedItem as AlisOdemeSatiri)?.Veri.Id);
        if (uyari is not null)
            await DisplayAlertAsync(uyari.Baslik, uyari.Mesaj, "Tamam");
    }
    private static async Task<SecilenDosya?> BelgeSecAsync()
    {
        var dosya = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = "PDF, PNG veya JPEG belge seçin",
            FileTypes = DosyaSecimTurleri.Belge
        });
        return dosya is null ? null : new SecilenDosya(dosya.FileName, dosya.OpenReadAsync);
    }
    private async void BelgeIndirTiklandi(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: BelgeDto belge } && !_vm.Mesgul)
            await DosyaIslemleri.IndirVeKaydetAsync(this, hedef => _vm.BelgeIndirAsync(belge, hedef), disKaynak: true);
    }
    /// <summary>Kaldırma yumuşaktır (gap-denetim-izi-gozlemlenebilirlik-9): belge ve kaldırma kaydı saklanır. Editör için gerekçe
    /// zorunludur (boşsa model göndermez ve söyler), alıcı için isteğe bağlıdır; vazgeçilirse ya da pencere açıkken oturum
    /// değişirse hiçbir şey gönderilmez (GerekceyleAsync).</summary>
    private async void BelgeSilTiklandi(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: BelgeDto belge } || _vm.Mesgul)
            return;
        await _vm.GerekceyleAsync(() => DisplayPromptAsync("Belgeyi kaldır", _vm.EditorMu
                ? $"{belge.DosyaAdi} listeden kaldırılacak; içeriği ve kaldırma kaydı saklanır. Kaldırma gerekçesini yazın (zorunlu)."
                : $"{belge.DosyaAdi} listeden kaldırılacak; editör kaldırılan belgeyi görmeye devam eder. İsterseniz gerekçe yazın.",
            "Kaldır", "Vazgeç", placeholder: "Gerekçe", maxLength: 2000), (gerekce, _) => _vm.BelgeSilAsync(belge, gerekce), bosGerekceGecerli: true);
    }
}
