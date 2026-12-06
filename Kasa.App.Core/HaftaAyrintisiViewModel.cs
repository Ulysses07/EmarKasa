using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;
using GiderTuruListesi = Kasa.Core.GiderTuruListesi;

namespace Kasa.App.Core;

/// <summary>Haftanın ayrıntısı (docs/specs/2026-12-03-haftanin-ayrintisi.md "Masaüstü / iOS"): özet, Ödenenler ve Ödenecekler (kanal
/// sütunları + Kanal dışı + Toplam), tahmini hafta sonu. Yalnız okur (izleyici de görür). Hata kendi iletisidir (<see cref="TemelViewModel.Hata"/>):
/// Haftalık listesi bozulmaz, ekranda önceki haftanın verisi (soluk) kalır. Hangi haftanın gösterildiği yanıttan okunur; yükleme
/// başarısızsa gezinme gösterilen haftadan sürer. Önceki hafta için takip başlangıcı burada bilinmez: sunucunun 400 iletisi
/// ("Tarih takip başlangıcından önce olamaz.") bu modelin hatası olarak görünür.</summary>
public partial class HaftaAyrintisiViewModel : RaporViewModel
{
    /// <summary>Sunucunun ileri sınırı (HaftaAyrintisiServisi.EnCokIleriGun): bugünden en çok 56 gün sonrasının haftası.</summary>
    public const int EnCokIleriGun = 56;
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    private readonly IKasaApi _api;
    private readonly TimeProvider _zaman;
    private DateOnly? _istenen;

    public HaftaAyrintisiViewModel(IKasaApi api, BaglantiDurumu? baglanti = null, AuthViewModel? auth = null, TimeProvider? zaman = null) : base(baglanti, auth)
    {
        _api = api;
        _zaman = zaman ?? TimeProvider.System;
    }

    private DateOnly Bugun => DateOnly.FromDateTime(_zaman.GetLocalNow().DateTime);

    /// <summary>Gösterilen haftanın yanıtı; yok: henüz yüklenmedi.</summary>
    [ObservableProperty] private HaftaAyrintisiDto? _veri;
    [ObservableProperty] private string _baslik = "";
    /// <summary>Haftanın durumu (<see cref="HaftaDurumlari"/> kodu); yüklenmediyse boş.</summary>
    [ObservableProperty] private string _durum = "";
    [ObservableProperty] private string? _uyari;
    [ObservableProperty] private string? _buguneKadarNotu;
    [ObservableProperty] private string? _odenenBos;
    [ObservableProperty] private string? _odenecekBos;
    /// <summary>Ödenecekler bölümü geçmiş haftada gösterilmez (o haftanın kalemi ya ödendi ya da bugünün haftasında gecikmiş görünür).</summary>
    [ObservableProperty] private bool _odenecekBolumuVar;
    [ObservableProperty] private HaftaToplamSatiri? _odenenToplami;
    [ObservableProperty] private HaftaToplamSatiri? _odenecekToplami;

    public ObservableCollection<string> KanalAdlari { get; } = new();
    public ObservableCollection<HaftaOzetSatiri> OzetSatirlari { get; } = new();
    public ObservableCollection<HaftaKalemSatiri> Odenenler { get; } = new();
    public ObservableCollection<HaftaKalemSatiri> Odenecekler { get; } = new();
    public ObservableCollection<HaftaTahminSatiri> TahminSatirlari { get; } = new();
    /// <summary>Bu haftanın özetinin ve tahminin notu (spec sabit iletisi).</summary>
    public const string BuHaftaNotu = "Bugüne kadar girilmiş gelir ve giderle.";
    public string TahminNotu => BuHaftaNotu;

    protected override void SonVeriyiSifirla()
    {
        base.SonVeriyiSifirla();
        _istenen = null;
        Veri = null;
        Baslik = "";
        Durum = "";
        Uyari = null;
        BuguneKadarNotu = null;
        OdenenBos = OdenecekBos = null;
        OdenecekBolumuVar = false;
        OdenenToplami = OdenecekToplami = null;
        KanalAdlari.Clear();
        OzetSatirlari.Clear();
        Odenenler.Clear();
        Odenecekler.Clear();
        TahminSatirlari.Clear();
        GezinmeDurumunuBildir();
    }

    /// <summary>Gösterilen haftayı yeniler (yüklenmediyse bugünün haftasını getirir).</summary>
    public override Task YukleAsync() => YukleAsync(Veri?.Baslangic ?? _istenen ?? Bugun);

    /// <summary>Verilen günü içeren haftayı yükler (yeni istek öncekini eskitir).</summary>
    public Task YukleAsync(DateOnly tarih)
    {
        _istenen = tarih;
        return RaporYukleAsync(ct => _api.HaftaAyrintisiAsync(tarih, ct), Uygula);
    }

    private void Uygula(HaftaAyrintisiDto d)
    {
        var kanallar = d.Kanallar.ToList();
        Veri = d;
        Baslik = HaftaBasligi(d.Baslangic, d.Bitis);
        Durum = d.Durum;
        Uyari = string.IsNullOrWhiteSpace(d.Uyari) ? null : d.Uyari;
        BuguneKadarNotu = d.Durum == HaftaDurumlari.BuHafta ? BuHaftaNotu : null;
        KanalAdlari.Clear();
        foreach (var k in kanallar)
            KanalAdlari.Add(k);
        OzetSatirlari.Clear();
        if (d.Ozet is { } o)
        {
            foreach (var k in o.Kanallar)
                OzetSatirlari.Add(new HaftaOzetSatiri(k.Kanal, k.Gelen, k.Giden, k.Sonuc, k.Devir));
            OzetSatirlari.Add(new HaftaOzetSatiri("Toplam", o.ToplamGelen, o.ToplamGiden, o.KasaSonucu, o.KasaDevir));
        }
        Odenenler.Clear();
        foreach (var k in d.Odenenler)
            Odenenler.Add(new HaftaKalemSatiri(k, kanallar, false));
        Odenecekler.Clear();
        foreach (var k in d.Odenecekler)
            Odenecekler.Add(new HaftaKalemSatiri(k, kanallar, true));
        OdenenBos = d.Odenenler.Count == 0 ? "Bu hafta ödeme yok." : null;
        OdenecekBos = d.Odenecekler.Count == 0 ? "Bu haftaya vadesi düşen ödeme yok." : null;
        OdenecekBolumuVar = d.Durum != HaftaDurumlari.Gecmis;
        OdenenToplami = new HaftaToplamSatiri(Sirala(kanallar, d.Toplamlar.Odenen), d.Toplamlar.OdenenKanalDisi);
        OdenecekToplami = new HaftaToplamSatiri(Sirala(kanallar, d.Toplamlar.Odenecek), d.Toplamlar.OdenecekKanalDisi);
        TahminSatirlari.Clear();
        if (d.Tahmin is { } t)
        {
            foreach (var k in kanallar)
                TahminSatirlari.Add(new HaftaTahminSatiri(k, t.Kanallar.FirstOrDefault(x => x.Kanal == k)?.Tutar ?? 0m));
            TahminSatirlari.Add(new HaftaTahminSatiri("Kanal dışı", t.KanalDisi, Odenecek: true));
            TahminSatirlari.Add(new HaftaTahminSatiri(KanalEtiketleri.GenelKasa, t.GenelKasa));
        }
        GezinmeDurumunuBildir();
    }

    internal static IReadOnlyList<decimal> Sirala(IReadOnlyList<string> kanallar, IReadOnlyList<HaftaKanalTutari> tutarlar)
        => kanallar.Select(k => tutarlar.FirstOrDefault(t => t.Kanal == k)?.Tutar ?? 0m).ToList();

    /// <summary>"1–7 Aralık 2026"; tek günlük dönem "30 Kasım 2026" (telefondaki gibi); dönem ay sonunda kesildiği için normalde tek aydır,
    /// değilse "28 Kasım – 3 Aralık 2026".</summary>
    internal static string HaftaBasligi(DateOnly bas, DateOnly bit) => bas == bit
        ? bit.ToString("d MMMM yyyy", Tr)
        : bas.Month == bit.Month && bas.Year == bit.Year
            ? $"{bas.Day}–{bit.Day} {bit.ToString("MMMM yyyy", Tr)}"
            : $"{bas.ToString("d MMMM", Tr)} – {bit.ToString("d MMMM yyyy", Tr)}";

    /// <summary>Gösterilen haftanın ertesi günü bugünden 56 günden ileri değilse sonraki haftaya gidilebilir.</summary>
    public bool SonrakiHaftaVar => Veri is { } v && v.Bitis.AddDays(1) <= Bugun.AddDays(EnCokIleriGun);
    public bool OncekiHaftaVar => Veri is not null;

    private void GezinmeDurumunuBildir()
    {
        OnPropertyChanged(nameof(SonrakiHaftaVar));
        OnPropertyChanged(nameof(OncekiHaftaVar));
        OncekiHaftaCommand.NotifyCanExecuteChanged();
        SonrakiHaftaCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(OncekiHaftaVar))]
    private Task OncekiHaftaAsync() => OncekiHaftaVar ? YukleAsync(Veri!.Baslangic.AddDays(-1)) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(SonrakiHaftaVar))]
    private Task SonrakiHaftaAsync() => SonrakiHaftaVar ? YukleAsync(Veri!.Bitis.AddDays(1)) : Task.CompletedTask;
}

/// <summary>Özet satırı: bir kanalın (ya da son satırda genel toplamın) haftalık gelen, giden, sonuç ve devri.</summary>
public sealed record HaftaOzetSatiri(string Ad, decimal Gelen, decimal Giden, decimal Sonuc, decimal Devir);

/// <summary>Tahmini hafta sonu satırı: kanal, "Kanal dışı" ya da "Genel kasa" ve tutarı. <paramref name="Odenecek"/>: tutar bakiye değil ödenecek
/// toplamıdır (Kanal dışı); ödenen ve ödenecek kalemler gibi gider yönünde (kırmızı, eksi) gösterilir, artı yeşil bakiye gibi değil.</summary>
public sealed record HaftaTahminSatiri(string Ad, decimal Tutar, bool Odenecek = false);

/// <summary>Bölüm toplamı: kanal sütunu tutarları (ayrıntının kanal sırasıyla), kanal dışı ve toplam.</summary>
public sealed record HaftaToplamSatiri(IReadOnlyList<decimal> KanalTutarlari, decimal KanalDisi)
{
    public decimal Toplam => KanalTutarlari.Sum() + KanalDisi;
}

/// <summary>Ödenen ya da ödenecek kalemin satır görünümü. Kanal tutarları ayrıntının kanal sırasıyla (<see cref="HaftaAyrintisiViewModel.KanalAdlari"/>);
/// gecikmiş, otomatik ve not işaretleri olduğu gibi gösterilir (gecikmiş hesabı sunucunun). Ödenecekte kart ekstresinin kaynağı "Kart
/// ekstresi" yazılır (ödenince aynı kod "Kart ödemesi"dir); diğer kodlar Kasa kontrolünün adlarıyla yazılır.</summary>
public sealed record HaftaKalemSatiri(HaftaKalemiDto Veri, IReadOnlyList<string> Kanallar, bool Odenecek)
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public string TarihMetni => Veri.Tarih.ToString("dd MMM", Tr);
    public string Aciklama => Veri.Aciklama;
    /// <summary>Gider türünün adı (<see cref="GiderTuruListesi.Ad"/>); türü olmayan kalemde (kart, kredi, türsüz gider …) boş.</summary>
    public string? TurAdi => Veri.GiderTuru is { } tur ? GiderTuruListesi.Ad(tur) : null;
    public string KaynakAdi => Odenecek && Veri.Kaynak == HaftaOdenecekTurleri.KartEkstresi ? "Kart ekstresi"
        : Odenecek && Veri.Kaynak == HaftaOdenecekTurleri.IleriTarihliGider ? "İleri tarihli gider"
        : KasaKontrolMetni.HareketTuru(Veri.Kaynak);
    public bool Gecikmis => Veri.Gecikmis;
    public bool Otomatik => Veri.Otomatik;
    public string? Not => string.IsNullOrWhiteSpace(Veri.Not) ? null : Veri.Not;
    public IReadOnlyList<decimal> KanalTutarlari => HaftaAyrintisiViewModel.Sirala(Kanallar, Veri.Kanallar);
    public decimal KanalDisi => Veri.KanalDisi;
    public decimal Toplam => Veri.Toplam;
}
