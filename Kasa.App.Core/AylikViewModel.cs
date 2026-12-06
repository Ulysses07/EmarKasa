using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;

namespace Kasa.App.Core;

public partial class AylikViewModel : RaporViewModel
{
    private readonly IKasaApi _api;
    public AylikViewModel(IKasaApi api, BaglantiDurumu? baglanti = null, AuthViewModel? auth = null) : base(baglanti, auth)
    {
        _api = api;
        _turHatti = new SonIstekHatti(Yurutucu);
        var bugun = DateTime.Today;
        _yil = bugun.Year;
        _ay = bugun.Month;
    }

    /// <summary>K-4: oturum değişince ayın raporu da temizlenir (başka kullanıcının ayı görünmesin).</summary>
    protected override void SonVeriyiSifirla()
    {
        base.SonVeriyiSifirla();
        Rapor = null;
        TakipBaslangic = null;
        GiderTuruTemizle();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakipOncesi))]
    [NotifyPropertyChangedFor(nameof(TakipOncesiMetni))]
    private int _yil;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakipOncesi))]
    [NotifyPropertyChangedFor(nameof(TakipOncesiMetni))]
    private int _ay;

    // ---- takip başlangıcı (AY-03): öncesi ay boş durum gösterir, "‹" takibin ilk ayında kapanır ----
    /// <summary>Takip başlangıcı (ayarlardan; izleyiciye de açıktır). Alınamadıysa null: gezinme sınırsız kalır, hata yazılmaz.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TakipOncesi))]
    [NotifyPropertyChangedFor(nameof(TakipOncesiMetni))]
    private DateOnly? _takipBaslangic;

    private static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
    private int AyNo => Yil * 12 + Ay;
    /// <summary>Takip öncesi boş durum: gösterilen ay takibin başladığı aydan önce VE yüklenen rapor gerçekten boş. Eski veritabanlarında
    /// takip öncesi tarihli giderler aylık raporda uyarıyla kalır (K1); o ay normal raporla görünür. Rapor yüklenmediyse ya da
    /// yüklenemediyse boş durum gösterilmez.</summary>
    public bool TakipOncesi => TakipBaslangic is { } b && AyNo < b.Year * 12 + b.Month
        && Rapor is { } r && r.Yil == Yil && r.Ay == Ay && RaporBos(r);

    /// <summary>Boş rapor: hiçbir kanalda sıfırdan farklı tutar yok, dağılım bekleyen, genel gider/gelir ve kredi girişi sıfır, uyarı yok,
    /// ay kapatılmamış.</summary>
    private static bool RaporBos(AylikRaporDto r) => !r.Dondurulmus && string.IsNullOrWhiteSpace(r.VeriSagligiUyarisi)
        && r.DagilimBekleyenTutar == 0 && r.GenelGider == 0 && r.GenelGelir == 0 && (r.KrediGirisi ?? 0) == 0
        && r.Kanallar.All(k => k.Gelen == 0 && k.CariGiden == 0 && k.SabitGider == 0 && k.KrediKarti == 0 && k.OrtakPay == 0
            && k.AySonucu == 0 && k.KrediGirisi == 0);
    /// <summary>Takip öncesi ayın boş durum açıklaması; takip öncesi değilse ya da başlangıç bilinmiyorsa null.</summary>
    public string? TakipOncesiMetni => TakipOncesi && TakipBaslangic is { } b
        ? $"Takip {Tr.DateTimeFormat.GetMonthName(b.Month).ToLower(Tr)} {b.Year} ayında başladı; önceki aylar için kayıt yok."
        : null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DagilimBekliyor))]
    [NotifyPropertyChangedFor(nameof(GenelGiderVar))]
    [NotifyPropertyChangedFor(nameof(GenelGelirVar))]
    [NotifyPropertyChangedFor(nameof(GenelAySonucu))]
    [NotifyPropertyChangedFor(nameof(KrediGirisiVar))]
    [NotifyPropertyChangedFor(nameof(KrediGirisiToplam))]
    [NotifyPropertyChangedFor(nameof(AySonucuBasligi))]
    [NotifyPropertyChangedFor(nameof(Dondurulmus))]
    [NotifyPropertyChangedFor(nameof(DondurulmusMetni))]
    [NotifyPropertyChangedFor(nameof(VeriSagligiUyarisi))]
    [NotifyPropertyChangedFor(nameof(VeriSagligiUyarisiVar))]
    [NotifyPropertyChangedFor(nameof(TakipOncesi))]
    [NotifyPropertyChangedFor(nameof(TakipOncesiMetni))]
    private AylikRaporDto? _rapor;
    public bool DagilimBekliyor => Rapor?.DagilimBekleyenTutar > 0;
    public bool GenelGiderVar => Rapor?.GenelGider != 0 && Rapor is not null;
    public bool GenelGelirVar => Rapor?.GenelGelir != 0 && Rapor is not null;
    /// <summary>Kanal ay sonuçları ve genel kalemler. Kural 2'de kredi girişini içermez (K2); kural 1 ile dondurulmuş ayda takipli
    /// kredi çekimi kanal ay sonucunun içindedir.</summary>
    public decimal GenelAySonucu => Rapor is { } r ? r.Kanallar.Sum(k => k.AySonucu) - r.DagilimBekleyenTutar - r.GenelGider + r.GenelGelir : 0;

    /// <summary>K2: ayın kredi girişi (takipli ve eski kredi çekimi); kasaya girer, ay sonucuna dahil değildir. Kural 1 ile dondurulmuş
    /// ayda sunucu bu toplamı vermez (kredi Gelen'in içindedir).</summary>
    public decimal KrediGirisiToplam => Rapor?.KrediGirisi ?? 0;
    public bool KrediGirisiVar => Rapor?.KrediGirisi is { } k && k != 0;
    /// <summary>Kanal tablosunun tutar sütunu başlığı: kural 2'de ay sonucu kredi hariçtir.</summary>
    public string AySonucuBasligi => Rapor?.KuralSurumu is >= 2 ? "Kredi hariç ay sonucu" : "Ay sonucu";
    /// <summary>K4: kapatılmış ayın raporu kapatıldığı andaki haliyle gelir; sonraki kural değişiklikleri onu etkilemez.</summary>
    public bool Dondurulmus => Rapor?.Dondurulmus == true;
    public string? DondurulmusMetni => Rapor is { Dondurulmus: true } r
        ? "Bu ay kapatıldı: rapor kapatıldığı andaki haliyle gösteriliyor, sonraki kural değişiklikleri bu ayı etkilemez."
          + (r.KuralSurumu is null or < 2 ? " Bu raporda takipli kredi çekimi Gelen ve Ay sonucu içindedir." : "")
        : null;
    /// <summary>K1: tutarları değiştirmeyen veri sağlığı uyarısı (ör. takip başlangıcından önce tarihli giderler).</summary>
    public string? VeriSagligiUyarisi => Rapor?.VeriSagligiUyarisi;
    public bool VeriSagligiUyarisiVar => !string.IsNullOrWhiteSpace(Rapor?.VeriSagligiUyarisi);

    public override Task YukleAsync()
    {
        var yil = Yil;
        var ay = Ay;
        // Gider türü dağılımı aylık rapordan bağımsız istenir: biri hata verirse öbürü görünür kalır.
        var turler = GiderTurleriYukleAsync(yil, ay);
        var rapor = RaporYukleAsync($"{yil}-{ay}", () => _api.AylikAsync(yil, ay), rapor => Rapor = rapor);
        return Task.WhenAll(rapor, turler, TakipBaslangiciYukleAsync());
    }

    /// <summary>Takip başlangıcı rapordan bağımsız istenir; alınamazsa son bilinen değer kalır ve hata sayfaya yazılmaz (gezinme yalnız
    /// sınırsız kalır, rapor kendi hatasını söyler).</summary>
    private async Task TakipBaslangiciYukleAsync()
    {
        try
        {
            if (await _api.AyarlarAsync() is { } ayar)
                TakipBaslangic = ayar.TakipBaslangic;
        }
        catch (Exception) { /* sınır bilinmiyor: "‹" kapanmaz */ }
    }

    // ---- gider türü dağılımı (docs/specs/2026-12-02-gider-turleri.md "Aylık sayfa") ----
    // Dondurulmuş (kilitli ay) aylık raporun parçası değildir, her açılışta kayıtlardan hesaplanır ve kendi uyarısını taşıyabilir; kanal satırları
    // aylık raporla sırayla eşleşir ama kilitli ayda yeniden adlandırılmış kanalın adı farklı olabilir: bu raporun kendi kanal adları gösterilir.
    private readonly SonIstekHatti _turHatti;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GiderTuruSatirlari))]
    [NotifyPropertyChangedFor(nameof(GiderTuruKanalAdlari))]
    [NotifyPropertyChangedFor(nameof(GiderTuruUyarisi))]
    [NotifyPropertyChangedFor(nameof(GiderTuruUyarisiVar))]
    [NotifyPropertyChangedFor(nameof(PosOzetiMetni))]
    private GiderTuruRaporuDto? _giderTuruRaporu;
    /// <summary>Tür dağılımının kendi yükleme hatası (aylık rapor yine görünür); başarıda kalkar.</summary>
    [ObservableProperty] private string? _giderTuruHatasi;
    [ObservableProperty] private bool _giderTuruYukleniyor;

    /// <summary>Türler satırda (sunucunun sırasıyla; türü belirlenmemiş en sonda), kanallar sütunda.</summary>
    public IReadOnlyList<GiderTuruSatiri> GiderTuruSatirlari => GiderTuruRaporu?.Satirlar ?? [];
    /// <summary>Tür tablosunun kanal sütun başlıkları (raporun sırasıyla; her satırda aynı).</summary>
    public IReadOnlyList<string> GiderTuruKanalAdlari => GiderTuruRaporu?.Satirlar.FirstOrDefault()?.Kanallar.Select(k => k.Kanal).ToList() ?? [];
    /// <summary>Kilitli ayda kanal toplamları dondurulmuş raporla uyuşmuyorsa sunucunun uyarısı (rakamlar uydurulmaz); yoksa null.</summary>
    public string? GiderTuruUyarisi => string.IsNullOrWhiteSpace(GiderTuruRaporu?.Uyari) ? null : GiderTuruRaporu!.Uyari;
    public bool GiderTuruUyarisiVar => GiderTuruUyarisi is not null;
    /// <summary>POS komisyonu satırı: "POS komisyonu: X ₺, kart satışının %Y'si"; oran yoksa (brüt kart satışı yok) yalnız tutar; ayda POS verisi
    /// yoksa null.</summary>
    public string? PosOzetiMetni => GiderTuruRaporu?.Pos.Toplam is { } pos && (pos.PosKomisyonu != 0 || pos.BrutKartSatisi != 0)
        ? $"POS komisyonu: {Bicim.Tl(pos.PosKomisyonu)} ₺" + (pos.Oran is { } oran ? $", kart satışının %{Bicim.Yuzde(oran)}'si" : "")
        : null;

    private async Task GiderTurleriYukleAsync(int yil, int ay)
    {
        var bilet = _turHatti.Baslat();
        GiderTuruYukleniyor = true;
        try
        {
            var rapor = await _api.GiderTurleriAsync(yil, ay, bilet.Iptal);
            // Son istek kazanır; sayfa bu arada başka aya geçtiyse eski ayın dağılımı gösterilmez.
            if (!_turHatti.Guncel(bilet) || yil != Yil || ay != Ay)
                return;
            GiderTuruRaporu = rapor;
            GiderTuruHatasi = null;
        }
        catch (OperationCanceledException) when (bilet.Iptal.IsCancellationRequested) { /* vazgeçildi: hata değil */ }
        catch (Exception hata) when (_turHatti.Guncel(bilet) && yil == Yil && ay == Ay)
        {
            // Bağlantı kopukken hata sayfaya yazılmaz (kabuk şeridi söyler); gösterilen aynı ayın son dağılımı kalır.
            if (!(Yurutucu.BaglantiHatasi(hata) && BaglantiKopuk))
                GiderTuruHatasi = OkumaHataMesaji(hata);
        }
        catch (Exception) { /* eskiyen isteğin hatası yansımaz */ }
        finally
        {
            if (_turHatti.Guncel(bilet))
                GiderTuruYukleniyor = false;
            _turHatti.Bitir(bilet);
        }
    }

    private void GiderTuruTemizle()
    {
        _turHatti.Birak();
        GiderTuruRaporu = null;
        GiderTuruHatasi = null;
        GiderTuruYukleniyor = false;
    }

    /// <summary>Ekrandan ayrılınca süren tür dağılımı isteği de iptal edilir; sonucu ve hatası ekrana yansımaz.</summary>
    public override void EkrandanAyril()
    {
        base.EkrandanAyril();
        _turHatti.Birak();
        GiderTuruYukleniyor = false;
    }

    partial void OnYilChanged(int value) => AyDegisti();
    partial void OnAyChanged(int value) => AyDegisti();

    /// <summary>Başka aya geçilince önceki ayın raporu bu ayınki gibi gösterilmez (son veri yalnız aynı ayın yenilemesinde korunur).</summary>
    private void AyDegisti()
    {
        if (GiderTuruRaporu is { } tur && (tur.Yil != Yil || tur.Ay != Ay))
        {
            GiderTuruRaporu = null;
            GiderTuruHatasi = null;
        }
        if (Rapor is not { } r || (r.Yil == Yil && r.Ay == Ay))
            return;
        Rapor = null;
        VeriVar = false;
        VeriEski = false;
        SonGuncelleme = null;
    }

    [RelayCommand]
    private Task OncekiAy()
    {
        if (Ay == 1)
        { Ay = 12; Yil--; }
        else
            Ay--;
        return YukleAsync();
    }

    [RelayCommand]
    private Task SonrakiAy()
    {
        if (Ay == 12)
        { Ay = 1; Yil++; }
        else
            Ay++;
        return YukleAsync();
    }
}
