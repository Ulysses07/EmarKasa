using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Kasa.App.Core;

/// <summary>Windows ve iOS menüsünün ortak ikon kaynakları. SVG çizimleri MauiImage olarak paketlenir;
/// MAUI bunları yoğunluğa uygun PNG dosyalarına dönüştürdüğü için kaynak adları .png uzantılıdır.</summary>
public static class MenuSimgeleri
{
    public const string Kasalar = "menu_kasalar.png";
    public const string KasaKontrolu = "menu_kasa_kontrolu.png";
    public const string Haftalik = "menu_haftalik.png";
    public const string Aylik = "menu_aylik.png";
    public const string Islemler = "menu_islemler.png";
    public const string Alislar = "menu_alislar.png";
    public const string AylikGiderler = "menu_aylik_giderler.png";
    public const string EkstreAktar = "menu_ekstre_aktar.png";
    public const string Kartlar = "menu_kartlar.png";
    public const string Krediler = "menu_krediler.png";
    public const string Cekler = "menu_cekler.png";
    public const string Cariler = "menu_cariler.png";
    public const string Bildirimler = "menu_bildirimler.png";
    public const string DisariAktar = "menu_disari_aktar.png";
    public const string Ayarlar = "menu_ayarlar.png";
    public const string Cikis = "menu_cikis.png";
}

/// <summary>Menü öğesinin tanımı: rol bölümü, başlık, simge ve Shell rotası (AppShell.xaml FlyoutItem Route).</summary>
public sealed record MenuTanimi(Bolum Bolum, string Baslik, string Simge, string Rota);

/// <summary>Menü grubunun tanımı: başlık ve sıralı öğeler.</summary>
public sealed record MenuGrupTanimi(string Baslik, IReadOnlyList<MenuTanimi> Ogeler);

/// <summary>Çizilen menü öğesi. Zemini iki durumdan biri belirler: <see cref="Secili"/> (SidebarActive) ya da
/// <see cref="UzerindeVurgu"/> (SidebarHover); ikisi aynı anda doğru olmaz, şablondaki iki DataTrigger çakışmaz.</summary>
public sealed partial class MenuOgesi : ObservableObject
{
    private readonly Action<MenuOgesi> _sec;

    /// <param name="bolum">Rol bölümü; Çıkış öğesinde null.</param>
    /// <param name="sec">Öğeye tıklanınca çağrılır (gezinme ya da çıkış).</param>
    public MenuOgesi(Bolum? bolum, string baslik, string simge, string rota, Action<MenuOgesi> sec)
    {
        Bolum = bolum;
        Baslik = baslik;
        Simge = simge;
        Rota = rota;
        _sec = sec;
    }

    public Bolum? Bolum { get; }
    public string Baslik { get; }

    /// <summary>Alçak pencerede (<see cref="MenuModeli.Sikisik"/>) öğe daha az yer kaplar; MenuModeli yazar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Yukseklik))]
    private bool _sikisik;

    /// <summary>Öğenin satır yüksekliği (şablonun HeightRequest'i).</summary>
    public double Yukseklik => Sikisik ? MenuModeli.SikisikOgeYuksekligi : MenuModeli.OgeYuksekligi;
    public string Simge { get; }
    public string Rota { get; }

    /// <summary>Sayı rozeti (Bildirimler: okunmamış bildirim sayısı; AppShell yazar); 0 iken görünmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RozetVar))]
    [NotifyPropertyChangedFor(nameof(RozetMetni))]
    [NotifyPropertyChangedFor(nameof(ErisimAdi))]
    private int _rozet;

    public bool RozetVar => Rozet > 0;

    /// <summary>Rozette yazan sayı; 99'dan büyükse "99+".</summary>
    public string RozetMetni => Rozet > 99 ? "99+" : Rozet.ToString(CultureInfo.InvariantCulture);

    /// <summary>Ekran okuyucunun okuduğu ad (öğe düğmesinin açıklaması): başlık; rozet varsa "Bildirimler, 3 okunmamış".</summary>
    public string ErisimAdi => Rozet > 0 ? $"{Baslik}, {RozetMetni} okunmamış" : Baslik;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UzerindeVurgu))]
    private bool _secili;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UzerindeVurgu))]
    private bool _uzerinde;

    /// <summary>Fare üzerinde ve öğe seçili değil: seçili öğe fareyle de seçili zemininde kalır.</summary>
    public bool UzerindeVurgu => Uzerinde && !Secili;

    [RelayCommand]
    private void Sec() => _sec(this);

    [RelayCommand]
    private void UzerineGel() => Uzerinde = true;

    [RelayCommand]
    private void Ayril() => Uzerinde = false;
}

/// <summary>Çizilen grup. Başlıksız grup (Çıkış) üstündeki ayırıcı çizgiyle ayrı durur. Alçak pencerede (<see cref="Sikisik"/>) grup
/// başlığı ve ayırıcının boşlukları küçülür.</summary>
public sealed partial class MenuGrubu(string? baslik, IReadOnlyList<MenuOgesi> ogeler) : ObservableObject
{
    public string? Baslik { get; } = baslik;
    public IReadOnlyList<MenuOgesi> Ogeler { get; } = ogeler;
    public bool BaslikVar => Baslik is not null;
    public bool Ayri => Baslik is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AyiriciUst))]
    [NotifyPropertyChangedFor(nameof(AyiriciAlt))]
    [NotifyPropertyChangedFor(nameof(BaslikUst))]
    [NotifyPropertyChangedFor(nameof(BaslikAlt))]
    private bool _sikisik;

    /// <summary>Ayırıcı çizginin üstündeki ve altındaki boşluk (şablonda saydam ayraçların yüksekliği).</summary>
    public double AyiriciUst => Sikisik ? 4 : 10;
    public double AyiriciAlt => Sikisik ? 4 : 8;

    /// <summary>Grup başlığının üstündeki ve altındaki boşluk.</summary>
    public double BaslikUst => Sikisik ? 6 : 14;
    public double BaslikAlt => Sikisik ? 3 : 6;
}

/// <summary>
/// Masaüstü menüsünün tek kaynağı (tasarım 2026-09-30 §1): grup ve öğe sırası, başlık, simge ve rota. Görünen öğeler
/// bugünkü rol kuralıyla (<see cref="SekmeModeli.Bolumler"/>) verilen bölümlerdir; öğesi kalmayan grup çizilmez, Çıkış
/// grupların altında ayrı durur. Girişe dönüşte (boş bölüm listesi) menü boşalır. Seçili öğe Shell'in konumundan gelir
/// (<see cref="RotaSecildi"/>). Gezinme ve çıkış kabuğun işidir: model yalnız olay bildirir (Windows'tan bağımsız sınanır).
/// </summary>
public sealed partial class MenuModeli : ObservableObject
{
    public const string CikisBasligi = "Çıkış";

    /// <summary>Menü öğesinin satır yüksekliği (rahat) ve alçak pencerede (<see cref="Sikisik"/>) küçültülmüşü.</summary>
    public const double OgeYuksekligi = 38;
    public const double SikisikOgeYuksekligi = 32;

    /// <summary>Pencere (kabuk) bu yüksekliğin altındaysa menü sıkışır: 16 öğeli editör menüsü rahat ölçüyle ~850 px ister, sıkışık
    /// ölçüyle ~690 px; ikisi de sığmazsa menü kaydırılır.</summary>
    public const double SikisikPencereYuksekligi = 820;

    /// <summary>Kabuk yüksekliği henüz ölçülmediyse (0, -1) menü rahat kalır.</summary>
    public static bool SikisikMi(double pencereYuksekligi) => pencereYuksekligi > 0 && pencereYuksekligi < SikisikPencereYuksekligi;

    public static IReadOnlyList<MenuGrupTanimi> Duzen { get; } =
    [
        new("Özet",
        [
            new(Bolum.Panel, "Kasalar", MenuSimgeleri.Kasalar, "panel"),
            new(Bolum.KasaKontrolu, "Kasa kontrolü", MenuSimgeleri.KasaKontrolu, "kasakontrolu"),
            new(Bolum.Haftalik, "Haftalık", MenuSimgeleri.Haftalik, "haftalik"),
            new(Bolum.Aylik, "Aylık", MenuSimgeleri.Aylik, "aylik"),
        ]),
        new("Kayıtlar",
        [
            new(Bolum.Islemler, "İşlemler", MenuSimgeleri.Islemler, "islemler"),
            new(Bolum.Alislar, "Alışlar", MenuSimgeleri.Alislar, "alislar"),
            new(Bolum.AylikGiderler, "Aylık giderler", MenuSimgeleri.AylikGiderler, "aylikgiderler"),
            new(Bolum.EkstreAktar, "Ekstre içe aktar", MenuSimgeleri.EkstreAktar, "ekstreaktar"),
            new(Bolum.Cariler, "Cariler", MenuSimgeleri.Cariler, "cariler"),
        ]),
        new("Kart, kredi ve çek",
        [
            new(Bolum.Kartlar, "Kartlar", MenuSimgeleri.Kartlar, "kartlar"),
            new(Bolum.Krediler, "Krediler", MenuSimgeleri.Krediler, "krediler"),
            new(Bolum.Cekler, "Çekler", MenuSimgeleri.Cekler, "cekler"),
        ]),
        new("Diğer",
        [
            new(Bolum.Bildirimler, "Bildirimler", MenuSimgeleri.Bildirimler, "bildirimler"),
            new(Bolum.DisariAktar, "Rapor dışa aktar", MenuSimgeleri.DisariAktar, "disariaktar"),
            new(Bolum.Ayarlar, "Ayarlar", MenuSimgeleri.Ayarlar, "ayarlar"),
        ]),
    ];

    private string? _seciliRota;

    /// <summary>Bölüm rozetleri: menü yeniden kurulunca (Goster) korunur, girişe dönüşte (boş bölüm listesi) silinir.</summary>
    private readonly Dictionary<Bolum, int> _rozetler = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Ogeler))]
    private IReadOnlyList<MenuGrubu> _gruplar = [];

    /// <summary>Alçak pencerede öğe yüksekliği ve grup boşlukları küçülür (UX MN-03); menü yine kaydırılabilir kalır.</summary>
    [ObservableProperty]
    private bool _sikisik;

    partial void OnSikisikChanged(bool value) => SikisikUygula();

    partial void OnGruplarChanged(IReadOnlyList<MenuGrubu> value) => SikisikUygula();

    private void SikisikUygula()
    {
        foreach (var grup in Gruplar)
        {
            grup.Sikisik = Sikisik;
            foreach (var oge in grup.Ogeler)
                oge.Sikisik = Sikisik;
        }
    }

    /// <summary>Bir öğeye tıklandı: kabuk bu rotaya (//rota) gider.</summary>
    public event EventHandler<string>? GitIstendi;

    /// <summary>Çıkış'a tıklandı: kabuk oturumu kapatıp girişe döner.</summary>
    public event EventHandler? CikisIstendi;

    public IEnumerable<MenuOgesi> Ogeler => Gruplar.SelectMany(g => g.Ogeler);

    /// <summary>Menüyü verilen bölümlerle kurar (AppShell.MenuyuGoster: role göre ya da girişe dönüşte boş).</summary>
    public void Goster(IReadOnlyCollection<Bolum> bolumler)
    {
        if (bolumler.Count == 0)
            _rozetler.Clear();
        var gruplar = new List<MenuGrubu>();
        foreach (var grup in Duzen)
        {
            var ogeler = grup.Ogeler.Where(o => bolumler.Contains(o.Bolum))
                .Select(o => new MenuOgesi(o.Bolum, o.Baslik, o.Simge, o.Rota, Sec) { Rozet = _rozetler.GetValueOrDefault(o.Bolum) }).ToList();
            if (ogeler.Count > 0)
                gruplar.Add(new MenuGrubu(grup.Baslik, ogeler));
        }
        if (gruplar.Count > 0)
            gruplar.Add(new MenuGrubu(null, [new MenuOgesi(null, CikisBasligi, MenuSimgeleri.Cikis, "", _ => CikisIstendi?.Invoke(this, EventArgs.Empty))]));
        Gruplar = gruplar;
        SeciliyiYansit();
    }

    /// <summary>Bölümün rozet sayısı (AppShell: Bildirimler için okunmamış bildirim sayısı); negatif sayı 0'dır. Bölüm menüde yoksa
    /// yalnız saklanır.</summary>
    public void RozetAyarla(Bolum bolum, int sayi)
    {
        _rozetler[bolum] = Math.Max(0, sayi);
        foreach (var oge in Ogeler.Where(o => o.Bolum == bolum))
            oge.Rozet = _rozetler[bolum];
    }

    /// <summary>Shell'in yeni konumu (ShellNavigatedEventArgs.Current.Location): o rotanın öğesi seçili olur.</summary>
    public void RotaSecildi(string? konum)
    {
        _seciliRota = RotaAdi(konum);
        SeciliyiYansit();
    }

    /// <summary>"//kartlar?KartId=3" → "kartlar": baştaki eğik çizgiler atılır, ilk '/' ya da '?' işaretine kadar alınır;
    /// sonuç boşsa (örn. "//") null döner.</summary>
    public static string? RotaAdi(string? konum)
    {
        if (string.IsNullOrWhiteSpace(konum))
            return null;
        var ad = konum.TrimStart('/');
        var son = ad.IndexOfAny(['/', '?']);
        var sonuc = son < 0 ? ad : ad[..son];
        return string.IsNullOrEmpty(sonuc) ? null : sonuc;
    }

    /// <summary>Bölümün Shell rotası (AppShell.xaml FlyoutItem Route ile aynı; MauiKayitTutarliligiTests sınar).</summary>
    public static string Rota(Bolum bolum) => Duzen.SelectMany(g => g.Ogeler).Single(o => o.Bolum == bolum).Rota;

    private void SeciliyiYansit()
    {
        foreach (var oge in Ogeler)
            oge.Secili = oge.Bolum is not null && oge.Rota == _seciliRota;
    }

    private void Sec(MenuOgesi oge) => GitIstendi?.Invoke(this, oge.Rota);
}
