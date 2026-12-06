using System.Globalization;
using Kasa.App.Converters;
using Kasa.App.Core;

namespace Kasa.App.Views;

/// <summary>Haftanın ayrıntısı (docs/specs/2026-12-03-haftanin-ayrintisi.md "Masaüstü / iOS"). Haftalık listesinden <c>haftaayrinti?tarih=yyyy-MM-dd</c>
/// rotasıyla açılan, Haftalık'ın üstüne yığılan sayfadır (masaüstünde gezinme çubuğu gizli olduğundan geri dönüş "← Haftalık" düğmesidir).
/// Kanal sayısı yanıttan geldiği için tablolar sütunlarıyla kodla kurulur; yalnız okur, yazma eylemi yoktur.</summary>
public partial class HaftaAyrintisiPage : ContentPage, Controls.IYenilenebilir, IQueryAttributable
{
    /// <summary>Shell rotası (AppShell kaydeder; Haftalık sayfası bununla açar).</summary>
    public const string Rota = "haftaayrinti";
    public const string TarihAnahtari = "tarih";

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly ParaBicimConverter Para = new();
    private static readonly ParaRenkConverter Renk = new();
    private const double AdSutunu = 150, KalemSutunu = 300, TarihSutunu = 64, TutarSutunu = 108;

    /// <summary>Kabuğun "Yeniden dene"si ve bağlantının geri gelmesi: gösterilen hafta yenilenir.</summary>
    public Task YenileAsync() => _vm.YukleAsync();

    private readonly HaftaAyrintisiViewModel _vm;
    private DateOnly? _istenen;
    private bool _cizimBekliyor;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(TarihAnahtari, out var deger)
            && DateOnly.TryParseExact(deger?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var tarih))
            _istenen = tarih;
    }

    public HaftaAyrintisiPage(HaftaAyrintisiViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        // Yanıt uygulanırken Veri koleksiyonlardan önce değişir: tablolar uygulama bitince (aynı iş parçacığında, hemen ardından) çizilir.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(HaftaAyrintisiViewModel.Veri) || _cizimBekliyor)
                return;
            _cizimBekliyor = true;
            Dispatcher.Dispatch(() =>
            {
                _cizimBekliyor = false;
                TablolariCiz();
            });
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_istenen is { } tarih)
        {
            _istenen = null;
            await _vm.YukleAsync(tarih);
        }
        else if (_vm.Veri is null)
            await _vm.YukleAsync();
    }

    /// <summary>Başka ekrana geçince süren rapor isteği iptal edilir.</summary>
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.EkrandanAyril();
    }

    private async void HaftalikaDonTiklandi(object? sender, EventArgs e) => await Shell.Current.GoToAsync("..");

    private void TablolariCiz()
    {
        var kanallar = _vm.KanalAdlari.ToList();
        OzetKarti.IsVisible = _vm.OzetSatirlari.Count > 0;
        OzetYeri.Content = _vm.OzetSatirlari.Count > 0 ? OzetTablosu() : null;
        OdenenYeri.Content = _vm.Odenenler.Count > 0 && _vm.OdenenToplami is { } odenen ? KalemTablosu(_vm.Odenenler, kanallar, odenen) : null;
        OdenecekYeri.Content = _vm.Odenecekler.Count > 0 && _vm.OdenecekToplami is { } odenecek ? KalemTablosu(_vm.Odenecekler, kanallar, odenecek) : null;
        TahminKarti.IsVisible = _vm.TahminSatirlari.Count > 0;
        TahminYeri.Content = _vm.TahminSatirlari.Count > 0 ? TahminTablosu() : null;
    }

    // ---- tablolar ----

    /// <summary>Kanal satırları ve son satır "Toplam": gelen, giden (gider eksi, kırmızı), sonuç, devir.</summary>
    private Grid OzetTablosu()
    {
        var g = Izgara([AdSutunu, TutarSutunu, TutarSutunu, TutarSutunu, TutarSutunu]);
        Baslik(g, 1, "", "Gelen", "Giden", "Sonuç", "Devir");
        for (var i = 0; i < _vm.OzetSatirlari.Count; i++)
        {
            var o = _vm.OzetSatirlari[i];
            var toplam = i == _vm.OzetSatirlari.Count - 1;
            var r = SatirEkle(g, false);
            Ekle(g, Yazi(o.Ad, kalin: toplam), r, 0);
            Ekle(g, Artili(o.Gelen, toplam), r, 1);
            Ekle(g, Gider(o.Giden, toplam), r, 2);
            Ekle(g, Artili(o.Sonuc, toplam), r, 3);
            Ekle(g, Artili(o.Devir, toplam), r, 4);
        }
        return g;
    }

    /// <summary>Kanal başına tahmini hafta sonu bakiyesi, Kanal dışı ve Genel kasa.</summary>
    private Grid TahminTablosu()
    {
        var g = Izgara([AdSutunu, TutarSutunu]);
        Baslik(g, 1, "", "Tutar");
        for (var i = 0; i < _vm.TahminSatirlari.Count; i++)
        {
            var t = _vm.TahminSatirlari[i];
            var son = i == _vm.TahminSatirlari.Count - 1;
            var r = SatirEkle(g, false);
            Ekle(g, Yazi(t.Ad, kalin: son), r, 0);
            // Kanal dışı ödenecek toplamıdır: bakiye gibi artı yeşil değil, ödenecek kalemler gibi gider yönünde (kırmızı) gösterilir.
            Ekle(g, t.Odenecek ? Gider(t.Tutar, son) : Artili(t.Tutar, son), r, 1);
        }
        return g;
    }

    /// <summary>Tarih, kalem (açıklama; ikinci satırda tür ve kaynak; gecikmiş işareti; küçük not), kanal sütunları, Kanal dışı, Toplam; altta bölüm toplamı.</summary>
    private static Grid KalemTablosu(IEnumerable<HaftaKalemSatiri> kalemler, IReadOnlyList<string> kanallar, HaftaToplamSatiri toplamlar)
    {
        var genislikler = new List<double> { TarihSutunu, KalemSutunu };
        genislikler.AddRange(kanallar.Select(_ => TutarSutunu));
        genislikler.Add(TutarSutunu);
        genislikler.Add(TutarSutunu);
        var g = Izgara(genislikler);
        Baslik(g, 2, ["Tarih", "Kalem", .. kanallar, "Kanal dışı", "Toplam"]);
        foreach (var k in kalemler)
        {
            var r = SatirEkle(g, k.Gecikmis);
            var tarih = Yazi(k.TarihMetni, ikincil: true);
            SemanticProperties.SetDescription(tarih, $"{k.TarihMetni}, {k.Aciklama}, toplam {Bicim.Tl(k.Toplam)}" + (k.Gecikmis ? ", gecikmiş" : ""));
            Ekle(g, tarih, r, 0);
            Ekle(g, KalemHucresi(k), r, 1);
            for (var i = 0; i < kanallar.Count; i++)
                Ekle(g, Gider(k.KanalTutarlari[i], false, bosIse: true), r, 2 + i);
            Ekle(g, Gider(k.KanalDisi, false, bosIse: true), r, 2 + kanallar.Count);
            Ekle(g, Gider(k.Toplam, true), r, 3 + kanallar.Count);
        }
        var t = SatirEkle(g, false);
        Ekle(g, Yazi("Toplam", kalin: true), t, 0);
        for (var i = 0; i < kanallar.Count; i++)
            Ekle(g, Gider(toplamlar.KanalTutarlari[i], true), t, 2 + i);
        Ekle(g, Gider(toplamlar.KanalDisi, true), t, 2 + kanallar.Count);
        Ekle(g, Gider(toplamlar.Toplam, true), t, 3 + kanallar.Count);
        return g;
    }

    private static VerticalStackLayout KalemHucresi(HaftaKalemSatiri k)
    {
        var hucre = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        hucre.Add(new Label { Text = k.Aciklama, Style = Stil("LblRowPrimary"), FontAttributes = k.Gecikmis ? FontAttributes.Bold : FontAttributes.None });
        var ikinci = string.Join(" · ", new[] { k.TurAdi, k.KaynakAdi, k.Otomatik ? "otomatik" : null }.Where(x => !string.IsNullOrEmpty(x)));
        if (ikinci.Length > 0)
            hucre.Add(new Label { Text = ikinci, Style = Stil("LblRowSecondary"), FontSize = 12 });
        if (k.Gecikmis)
            hucre.Add(new Label { Text = "Gecikmiş", Style = Stil("LblError"), FontAttributes = FontAttributes.Bold });
        if (k.Not is { } not)
            hucre.Add(new Label { Text = not, Style = Stil("LblRowSecondary"), FontSize = 11.5, LineBreakMode = LineBreakMode.WordWrap });
        return hucre;
    }

    // ---- yardımcılar ----

    private static Grid Izgara(IEnumerable<double> genislikler)
    {
        var g = new Grid { Padding = new Thickness(18, 0), ColumnSpacing = 10, RowSpacing = 0 };
        foreach (var w in genislikler)
            g.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(w)));
        return g;
    }

    /// <summary>Başlık satırı; <paramref name="sayisalSutun"/>'dan başlayan sütunlar sağa yaslıdır.</summary>
    private static void Baslik(Grid g, int sayisalSutun, params string[] metinler)
    {
        var r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < metinler.Length; i++)
        {
            var etiket = new Label
            {
                Text = metinler[i],
                Style = Stil("LblRowSecondary"),
                Margin = new Thickness(0, 0, 0, 6),
                HorizontalTextAlignment = i >= sayisalSutun ? TextAlignment.End : TextAlignment.Start,
            };
            g.Add(etiket, i, r);
        }
    }

    /// <summary>Yeni satır: üstünde ayırıcı çizgi; gecikmişse tüm satır soluk kırmızı zeminde (hücrelerden önce eklenir, altta kalır).</summary>
    private static int SatirEkle(Grid g, bool gecikmis)
    {
        var r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if (gecikmis)
        {
            var zemin = new BoxView { Color = Renkli("NegSoft"), InputTransparent = true, Margin = new Thickness(-18, 0) };
            g.Add(zemin, 0, r);
            Grid.SetColumnSpan(zemin, g.ColumnDefinitions.Count);
        }
        var cizgi = new BoxView { Style = Stil("RowSeparator"), VerticalOptions = LayoutOptions.Start, Margin = new Thickness(-18, 0) };
        g.Add(cizgi, 0, r);
        Grid.SetColumnSpan(cizgi, g.ColumnDefinitions.Count);
        return r;
    }

    private static void Ekle(Grid g, View v, int satir, int sutun)
    {
        v.Margin = new Thickness(0, 9);
        g.Add(v, sutun, satir);
    }

    private static Label Yazi(string metin, bool kalin = false, bool ikincil = false) => new()
    {
        Text = metin,
        Style = Stil(ikincil ? "LblRowSecondary" : "LblRowPrimary"),
        FontAttributes = kalin ? FontAttributes.Bold : FontAttributes.None,
        VerticalOptions = LayoutOptions.Center,
    };

    /// <summary>İşaretsiz tutar (gelen, sonuç, devir, tahmin): artı yeşil, eksi kırmızı, sıfır gri.</summary>
    private static Label Artili(decimal tutar, bool kalin) => new()
    {
        Text = Bicim.Tl(tutar),
        Style = Stil("LblMoney"),
        TextColor = (Color)Renk.Convert(tutar, typeof(Color), null, Tr),
        FontAttributes = kalin ? FontAttributes.Bold : FontAttributes.None,
        VerticalOptions = LayoutOptions.Center,
    };

    /// <summary>Gider "−1.334,44" kırmızı (iade "+" yeşil); kanal hücresinde sıfır "–".</summary>
    private static Label Gider(decimal tutar, bool kalin, bool bosIse = false) => new()
    {
        Text = tutar == 0 && bosIse ? "–" : (string)Para.Convert(tutar, typeof(string), ParaBicimConverter.Gider, Tr),
        Style = Stil("LblMoney"),
        TextColor = (Color)Renk.Convert(tutar, typeof(Color), ParaBicimConverter.Gider, Tr),
        FontAttributes = kalin ? FontAttributes.Bold : FontAttributes.None,
        VerticalOptions = LayoutOptions.Center,
    };

    private static Style Stil(string anahtar) => (Style)Application.Current!.Resources[anahtar];
    private static Color Renkli(string anahtar) => (Color)Application.Current!.Resources[anahtar];
}
