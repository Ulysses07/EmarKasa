using Kasa.App.Core;
using Kasa.ApiClient;

namespace Kasa.App.Views;

/// <summary>Ayarlar > Kullanıcılar: alıcı hesapları (D11). Ekleme, düzenleme, şifre, aktiflik ve silme davranışı eskiden Alışlar
/// sayfasındakiyle aynıdır; mantık <see cref="AliciHesaplariViewModel"/>'dedir.</summary>
public partial class AliciHesaplariAlani : ContentView
{
    private readonly AliciHesaplariViewModel _vm;

    public AliciHesaplariAlani(AliciHesaplariViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    /// <summary>Alıcı hesabı silinir: tek pencere hem uyarır hem gerekçe ister. Hesap satırdan, pencere açılmadan yakalanır; boş
    /// gerekçe modele gider ve "Silme nedenini yazın." gösterilir.</summary>
    private async void AliciSilTiklandi(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: AliciDto alici } dugme || _vm.Mesgul || SayfaBul() is not { } page)
            return;
        dugme.IsEnabled = false;
        try
        {
            await _vm.GerekceyleAsync(() => page.DisplayPromptAsync("Alıcı hesabını sil",
                $"{alici.Ad} ({alici.Kullanici}): alıcı hesabı silinecek; açık oturumu kapanır. Bu işlem geri alınamaz. Silme nedenini yazın.",
                "Sil", "Vazgeç", placeholder: "Gerekçe", maxLength: 2000), (gerekce, oturum) => _vm.AliciSilAsync(alici, gerekce, oturum), bosGerekceGecerli: true);
        }
        finally { dugme.IsEnabled = true; }
    }

    private Page? SayfaBul()
    {
        for (Element? e = this; e is not null; e = e.Parent)
            if (e is Page sayfa)
                return sayfa;
        return null;
    }
}
