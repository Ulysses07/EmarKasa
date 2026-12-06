using Microsoft.Maui.Handlers;

namespace Kasa.App.WinUI;

/// <summary>Windows'ta yerel görünüm (docs/specs/2026-11-26-slop-temizligi.md §7):
/// <list type="bullet">
/// <item>Windows tip ölçeğinde Bold yoktur: kalın yazı (FontAttributes.Bold) etiket ve düğmede Semibold çizilir.</item>
/// <item>Form alanlarının tek görünümü: metin, seçim ve tarih kutusunun görünür sınırı FieldBorder çerçevesidir. WinUI denetiminin kendi
/// kenarı ve zemini kaldırılır (çerçevenin içinde ikinci bir kutu görünüyordu); odakta yalnız alt çizgi kalır.</item>
/// </list>
/// Kaynak anahtarları WinUI'nin hafif biçimlendirme (lightweight styling) anahtarlarıdır; denetimin kendi kaynaklarına yazılır, uygulamanın
/// geri kalanını etkilemez.</summary>
internal static class YerelGorunum
{
    private static readonly Microsoft.UI.Xaml.Thickness Sifir = new(0);
    private static readonly Microsoft.UI.Xaml.Thickness OdakCizgisi = new(0, 0, 0, 2);

    public static void Kur()
    {
        LabelHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (h, v) =>
        {
            if (v.Font.Weight >= FontWeight.Bold)
                h.PlatformView.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        });
        ButtonHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (h, v) =>
        {
            if (v is ITextStyle yazi && yazi.Font.Weight >= FontWeight.Bold)
                h.PlatformView.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        });
        // İletişim kutusu ana düğmesinin aksanı: ilk düğme kurulurken bir kez yazılır (uygulama kaynakları o zaman hazırdır).
        ButtonHandler.Mapper.AppendToMapping("DiyalogAksani", (_, _) => DiyalogAksaniniBirKezYaz());
        EntryHandler.Mapper.AppendToMapping("TekCerceve", (h, _) => Sade(h.PlatformView, "TextControl", odak: true));
        PickerHandler.Mapper.AppendToMapping("TekCerceve", (h, _) => Sade(h.PlatformView, "ComboBox", odak: false));
        // MAUI seçicinin başlığını (Title) WinUI'de kutunun üstündeki başlık satırı yapar: kutu iki satır yükseliyordu. Başlık, metin
        // girişindeki gibi yer tutucu olur; alan etiketi zaten kutunun üstündedir.
        // Başlık rengi eşlemesi (TitleColor) başlık satırını yeniden kurar: ikisinden sonra da kaldırılır.
        foreach (var anahtar in new[] { nameof(IPicker.Title), nameof(IPicker.TitleColor) })
            PickerHandler.Mapper.AppendToMapping(anahtar, (h, v) =>
            {
                h.PlatformView.Header = null;
                h.PlatformView.HeaderTemplate = null;
                h.PlatformView.PlaceholderText = v.Title ?? "";
            });
        DatePickerHandler.Mapper.AppendToMapping("TekCerceve", (h, _) => Sade(h.PlatformView, "CalendarDatePicker", odak: false));
    }

    private static void Sade(Microsoft.UI.Xaml.Controls.Control denetim, string onek, bool odak)
    {
        var r = denetim.Resources;
        Yaz(r, onek + "BorderThemeThickness", Sifir);
        if (odak)
        {
            Yaz(r, onek + "BorderThemeThicknessFocused", OdakCizgisi);
            // Odak çizgisi Windows vurgu mavisi değil, uygulamanın yeşili (seçim ve odak tek renk).
            if (Application.Current?.Resources.TryGetValue("Green", out var yesil) == true && yesil is Color renk)
                Yaz(r, onek + "BorderBrushFocused", new Microsoft.UI.Xaml.Media.SolidColorBrush(
                    Microsoft.UI.ColorHelper.FromArgb((byte)(renk.Alpha * 255), (byte)(renk.Red * 255), (byte)(renk.Green * 255), (byte)(renk.Blue * 255))));
        }
        // Her anahtar kendi fırçasını alır: aynı fırça nesnesi birden çok anahtara yazılınca WinUI COM hatası veriyordu.
        foreach (var durum in new[] { "", "PointerOver", "Pressed", "Focused", "Disabled" })
            Yaz(r, onek + "Background" + durum, Saydam());
        denetim.BorderThickness = Sifir;
        denetim.Background = Saydam();
    }

    /// <summary>WinUI iletişim kutularının (DisplayAlert: onay, gerekçe) ana düğmesi Windows vurgu mavisi değil uygulamanın yeşili olur
    /// (UX T-03). Ana düğmenin stili (AccentButtonStyle) AccentButton* kaynaklarını okur; bunlar uygulama kaynaklarında ezilir ve
    /// değerleri palet anahtarlarından (Green, GreenDark, DisabledBg) gelir: Colors.xaml tek kaynaktır, WinUI App.xaml'a renk yazılmaz.
    /// İletişim kutuları bundan sonra açılacağı için pencere oluşurken bir kez çağrılır.</summary>
    private static bool _aksanYazildi;

    private static void DiyalogAksaniniBirKezYaz()
    {
        if (_aksanYazildi || Application.Current is null)
            return;
        _aksanYazildi = true;
        DiyalogAksaniniYaz();
    }

    private static void DiyalogAksaniniYaz()
    {
        if (Application.Current?.Resources is not { } palet || Microsoft.UI.Xaml.Application.Current?.Resources is not { } kaynaklar)
            return;
        foreach (var (anahtar, paletAnahtari) in new (string, string?)[]
        {
            ("AccentButtonBackground", "Green"),
            ("AccentButtonBackgroundPointerOver", "GreenDark"),
            ("AccentButtonBackgroundPressed", "GreenDark"),
            ("AccentButtonBackgroundDisabled", "DisabledBg"),
            ("AccentButtonBorderBrush", "Green"),
            ("AccentButtonBorderBrushPointerOver", "GreenDark"),
            ("AccentButtonBorderBrushPressed", "GreenDark"),
            ("AccentButtonBorderBrushDisabled", "DisabledBg"),
            ("AccentButtonForeground", null),
            ("AccentButtonForegroundPointerOver", null),
            ("AccentButtonForegroundPressed", null),
            ("AccentButtonForegroundDisabled", null),
        })
        {
            var renk = Microsoft.UI.Colors.White;
            if (paletAnahtari is not null)
            {
                if (!palet.TryGetValue(paletAnahtari, out var o) || o is not Color c)
                    continue;
                renk = Microsoft.UI.ColorHelper.FromArgb((byte)(c.Alpha * 255), (byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255));
            }
            Yaz(kaynaklar, anahtar, new Microsoft.UI.Xaml.Media.SolidColorBrush(renk));
        }
    }

    private static Microsoft.UI.Xaml.Media.SolidColorBrush Saydam() => new(Microsoft.UI.Colors.Transparent);

    /// <summary>Görünüm ayarı sayfanın açılmasını hiçbir zaman engellemez: yazılamayan anahtar atlanır (denetim varsayılan görünümünde kalır).</summary>
    private static void Yaz(Microsoft.UI.Xaml.ResourceDictionary r, string anahtar, object deger)
    {
        try
        {
            r[anahtar] = deger;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Yerel görünüm anahtarı yazılamadı ({anahtar}): {ex.Message}");
        }
    }
}
