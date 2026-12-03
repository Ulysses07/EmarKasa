using System.ComponentModel;
using System.Globalization;
using Kasa.ApiClient;
using Kasa.App.Converters;
using Kasa.App.Core;
using Kasa.Core.Kodlar;

namespace Kasa.App.Views;

// Aylık sayfanın "Gider türleri" bölümü (docs/specs/2026-12-02-gider-turleri.md "Masaüstü / iOS"): türler satırda; kanallar, Ortak, Genel ve
// Dağılım bekleyen sütunlarda. Ad, sıra, kanal adları ve uyarı görünüm modelinden gelir; burada tür kodu ya da adı yazılmaz. Salt okunurdur
// (rol ayrımı gerekmez); tutarlar gider olarak eksi ve kırmızı yazılır (diğer sayfalarla aynı).
public partial class AylikPage
{
    private const double TurSutunu = 190, TutarSutunu = 120;
    private static readonly ParaBicimConverter Para = new();
    private static readonly ParaRenkConverter Renk = new();

    private void GiderTuruTablosunuKur()
    {
        _vm.PropertyChanged += GiderTuruDegisti;
        GiderTuruTablosunuYenile();
    }

    private void GiderTuruDegisti(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AylikViewModel.GiderTuruSatirlari) or nameof(AylikViewModel.GiderTuruKanalAdlari) or nameof(AylikViewModel.GiderTuruHatasi))
            GiderTuruTablosunuYenile();
    }

    private void GiderTuruTablosunuYenile()
    {
        var satirlar = _vm.GiderTuruSatirlari;
        // Bölüm yalnız tür verisi ya da kendi hatası varken görünür (hata aylık raporun hatasından ayrıdır).
        GiderTuruKarti.IsVisible = satirlar.Count > 0 || !string.IsNullOrWhiteSpace(_vm.GiderTuruHatasi);
        GiderTuruTablosu.Content = satirlar.Count == 0 ? null : GiderTuruIzgarasi(satirlar, _vm.GiderTuruKanalAdlari);
    }

    private static Grid GiderTuruIzgarasi(IReadOnlyList<GiderTuruSatiri> satirlar, IReadOnlyList<string> kanalAdlari)
    {
        // Sütunlar: Tür, kanallar (raporun sırasıyla), Ortak, Genel, Dağılım bekleyen, Toplam.
        var sutunSayisi = 1 + kanalAdlari.Count + 4;
        var izgara = new Grid { Padding = new Thickness(18, 0), ColumnSpacing = 12, RowSpacing = 0 };
        izgara.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(TurSutunu)));
        for (var i = 1; i < sutunSayisi; i++)
            izgara.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(TutarSutunu)));

        string[] basliklar = ["Tür", .. kanalAdlari, "Ortak gider", KanalEtiketleri.GenelKasa, "Dağılım bekleyen", "Toplam"];
        izgara.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var c = 0; c < basliklar.Length; c++)
        {
            var baslik = new Label { Text = basliklar[c], Style = Stil("LblRowSecondary"), Padding = new Thickness(0, 4, 0, 8), LineBreakMode = LineBreakMode.TailTruncation };
            if (c > 0)
                baslik.HorizontalTextAlignment = TextAlignment.End;
            izgara.Add(baslik, c, 0);
        }

        for (var r = 0; r < satirlar.Count; r++)
        {
            var satir = satirlar[r];
            var y = r + 1;
            izgara.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var ayirici = new BoxView { Style = Stil("RowSeparator") };
            izgara.Add(ayirici, 0, y);
            Grid.SetColumnSpan(ayirici, sutunSayisi);
            izgara.Add(new Label { Text = satir.Ad, Style = Stil("LblRowPrimary"), VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 14) }, 0, y);
            decimal[] tutarlar = [.. satir.Kanallar.Select(k => k.Tutar), satir.Ortak, satir.Genel, satir.DagilimBekleyen, satir.Toplam];
            for (var c = 0; c < tutarlar.Length; c++)
                izgara.Add(Tutar(tutarlar[c], kalin: c == tutarlar.Length - 1), 1 + c, y);
        }
        return izgara;
    }

    /// <summary>Gider tutarı: eksi ve kırmızı (iade artı ve yeşil), sıfır işaretsiz ve gri; sağa hizalı.</summary>
    private static Label Tutar(decimal tutar, bool kalin)
    {
        var etiket = new Label
        {
            Text = (string)Para.Convert(tutar, typeof(string), ParaBicimConverter.Gider, CultureInfo.CurrentCulture),
            Style = Stil("LblMoney"),
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 14),
            TextColor = (Color)Renk.Convert(tutar, typeof(Color), ParaBicimConverter.Gider, CultureInfo.CurrentCulture),
        };
        if (!kalin)
            etiket.FontAttributes = FontAttributes.None;
        return etiket;
    }

    private static Style Stil(string anahtar) => (Style)Application.Current!.Resources[anahtar];
}
