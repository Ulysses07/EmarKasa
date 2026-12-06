using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

// Sec ve Yeni artık [RelayCommand] değil (arayüz KutuSecCommand/YeniKartAcCommand kullanır, bkz. KartTakipViewModel.Gorunum.cs);
// testler bu iki metodu doğrudan çağırır (TakipKomutlariTests ve diğerleri), KutuSec'in "açıksa kapat" devrik mantığından
// etkilenmeden.
[assembly: InternalsVisibleTo("Kasa.App.Core.Tests")]

namespace Kasa.App.Core;

/// <param name="zaman">Kart kutularındaki "Son ödeme geçti" kuralının saati (yerel gün); verilmezse sistem saati. DI'da kayıtlı
/// değildir (isteğe bağlı parametre varsayılana düşer); testler sabit saat verir.</param>
public partial class KartTakipViewModel(IFinansTakipApi api, IKasaApi finans, AuthViewModel auth, IBenzerKayitApi? benzerlikApi = null,
    IKasaKontrolApi? kontrolApi = null, TimeProvider? zaman = null) : OturumluViewModel(auth), IKaydedilmemisForm
{
    private readonly TimeProvider _zaman = zaman ?? TimeProvider.System;
    public BenzerKayitKontrolu HarcamaBenzerlik { get; } = new(benzerlikApi ?? finans as IBenzerKayitApi);
    public BenzerKayitKontrolu OdemeBenzerlik { get; } = new(benzerlikApi ?? finans as IBenzerKayitApi);
    private readonly TekrarAnahtari _kayit = new();
    // Kart başına: başka karta geçiş, bir kartın yanıtı belirsiz kalan isteğinin anahtarını ezmez (KartFormlariniTemizle).
    private readonly KayitBasinaTekrarAnahtari _harcama = new(), _odeme = new(), _ekstre = new(), _iptal = new(), _durum = new(), _gecis = new(), _devirDuzelt = new(), _sil = new();
    private readonly OnizlemeOnay<KartTakipOdemeYaz, KartOdemeOnizlemeDto> _odemeOnizlemesi = new();
    private readonly OnizlemeOnay<KartGecisYaz, TakipGecisDto> _gecisOnizlemesi = new();
    private bool _gecisPaylariIzleniyor;
    // Web cardTransition gibi: kullanıcı K'ya dokunmadıkça alan kalan borç ile kart borcunun küçüğünü izler; elle
    // girilen tutar ezilmez. Sunucunun önizlemede önerdiği farklı tutar alana kendiliğinden yazılmaz, açık eylemle
    // (OnerilenleGecisOnizle, web'de "Önerilen tutarla yeniden önizle") uygulanır.
    private bool _oncedenSayilanElle, _oncedenSayilanOneriliyor;
    public ObservableCollection<KartTakipSatiri> Kartlar { get; } = new();
    public ObservableCollection<KanalDto> Kanallar { get; } = new();
    public ObservableCollection<EkstreSatiri> Ekstreler { get; } = new();
    public ObservableCollection<HarcamaSatiri> Harcamalar { get; } = new();
    public ObservableCollection<HarcamaSatiri> IadeKaynaklari { get; } = new();
    public ObservableCollection<KartOdemeSatiri> Odemeler { get; } = new();
    public ObservableCollection<TakipPayEditor> AcilisPaylari { get; } = new();
    public ObservableCollection<TakipPayEditor> HarcamaPaylari { get; } = new();
    public ObservableCollection<TakipPayEditor> GecisPaylari { get; } = new();
    public ObservableCollection<TakipPayEditor> DevirPaylari { get; } = new();
    [ObservableProperty] private KartTakipDto? _secili;
    [ObservableProperty] private string _ad = "";
    [ObservableProperty] private decimal _limit;
    [ObservableProperty] private int _kesimGunu = 1;
    [ObservableProperty] private int _sonOdemeGunu = 10;
    [ObservableProperty] private DateTime _acilisTarihi = DateTime.Today;
    [ObservableProperty] private decimal _acilisBorc;
    [ObservableProperty] private DateTime _harcamaTarihi = DateTime.Today;
    [ObservableProperty] private string _harcamaAciklama = "";
    [ObservableProperty] private decimal _harcamaTutari;
    [ObservableProperty] private HarcamaSatiri? _iadeKaynagi;
    [ObservableProperty] private int _taksitSayisi = 1;
    [ObservableProperty] private bool _ilkKesimVar;
    [ObservableProperty] private DateTime _ilkKesimTarihi = DateTime.Today;
    [ObservableProperty] private DateTime _odemeTarihi = DateTime.Today;
    [ObservableProperty] private decimal _odemeTutari;
    [ObservableProperty] private EkstreSatiri? _odemeEkstresi;
    private static readonly OdemeEkstreSecenegi EnEskiSecenek = new((EkstreSatiri?)null);
    /// <summary>Ödeme formunun ekstre seçenekleri: ilki "En eski açık ekstreler (önerilen)" (varsayılan), ardından ekstreler.</summary>
    public ObservableCollection<OdemeEkstreSecenegi> OdemeEkstreSecenekleri { get; } = new() { EnEskiSecenek };
    /// <summary>Seçicinin seçili seçeneği; <see cref="OdemeEkstresi"/> ile eşgüdümlüdür (ilk seçenek = null).</summary>
    [ObservableProperty] private OdemeEkstreSecenegi? _odemeSecimi = EnEskiSecenek;
    [ObservableProperty] private string _odemeNotu = "";
    [ObservableProperty] private string? _odemeOnizleme;
    /// <summary>Gösterilen ödeme önizlemesi güncel girdiye ait: "Onayla ve kaydet" yalnız bu doğruyken görünür ve çalışır.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OdemeKaydetCommand))]
    private bool _odemeOnizlemeGuncel;
    [ObservableProperty] private EkstreSatiri? _duzenlenenEkstre;
    [ObservableProperty] private DateTime _ekstreSonOdeme = DateTime.Today;
    [ObservableProperty] private bool _asgariVar;
    [ObservableProperty] private decimal _asgariTutar;
    [ObservableProperty] private string _gerekce = "";
    [ObservableProperty] private DateTime _gecisTarihi = DateTime.Today;
    [ObservableProperty] private decimal _gecisKalanBorc;
    [ObservableProperty] private decimal _oncedenSayilan;
    [ObservableProperty] private string _gecisAciklama = "";
    [ObservableProperty] private string? _gecisOnizleme;
    [ObservableProperty] private string? _gecisEngeli;
    [ObservableProperty] private bool _gecisOnay;
    /// <summary>Geçişli kartın eski borç devri (finance-2); açık eylemle (DevirYukle) okunur, kart değişince temizlenir.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DevirOzeti), nameof(DevirDuzeltilebilir))]
    private KartDevirDto? _devir;
    [ObservableProperty] private decimal _devirKalanBorc;
    [ObservableProperty] private decimal _devirOncedenSayilan;
    [ObservableProperty] private string _devirAciklama = "";
    /// <summary>Son önizlemede sunucunun önerdiği, girilenden farklı kasada önceden sayılan tutar; yoksa null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GecisOneriMetni), nameof(GecisOneriVar))]
    [NotifyCanExecuteChangedFor(nameof(OnerilenleGecisOnizleCommand))]
    private decimal? _gecisOnerilenTutar;
    public bool KartSecili => Secili is not null;
    public bool YeniKart => Secili is null;
    public bool YeniTakip => Secili?.YeniTakip == true;
    public bool EskiTakip => Secili is { YeniTakip: false };
    // Geçersiz metin (ParaAyristirici.Gecersiz) eksi olsa da iade girişi sayılmaz.
    public bool IadeGirisi => HarcamaTutari < 0 && ParaAyristirici.GecerliMi(HarcamaTutari);
    public bool HarcamaGirisi => !IadeGirisi;
    partial void OnHarcamaTutariChanged(decimal value) { OnPropertyChanged(nameof(IadeGirisi)); OnPropertyChanged(nameof(HarcamaGirisi)); if (value >= 0) IadeKaynagi = null; }
    public string KartOzeti => Secili is { } k ? new KartTakipSatiri(k, _zaman).Ozet : "Yeni kart bilgilerini girin.";
    public string KanalBorcOzeti => Secili?.KanalKartBorclari is { } paylar ? paylar.Count == 0 ? "Kayıtlı kanal kart borcu yok." : string.Join("\n", paylar.Select(p => TakipMetni.Paylar(new[] { p }))) : "Kanal kart borcu bilgisi alınamadı.";
    /// <summary>Eski karttan geçişin denetim izi (kural, açıklama, onay anındaki özet); geçiş yoksa null.</summary>
    public string? GecisKaydi => Secili?.Gecis is { } g ? TakipMetni.GecisKaydi(g) : null;
    /// <summary>İlk sürüm geçiş kalıntısı uyarısı; tahmini kasa farkı varsa tehlike, yalnız düşüş tarihi farklıysa bilgi.</summary>
    public string? GecisUyarisi => TakipMetni.GecisUyarisi(Secili?.Gecis);
    public bool GecisUyarisiTehlikeli => Secili?.Gecis is { TahminiKasaFarki: not 0 };
    /// <summary>Güncel önizleme sunucuca kabul edilebilir; değilse onay düğmesi kapalı ve GecisEngeli nedenini söyler.</summary>
    public bool GecisOnaylanabilir => _gecisOnizlemesi.Onizleme?.KabulEdilebilir == true;
    public bool GecisOneriVar => GecisOnerilenTutar is not null;
    /// <summary>Eski borç devri ve düzeltme sınırları metni; devir okunmadıysa null.</summary>
    public string? DevirOzeti => Devir is { } d ? TakipMetni.Devir(d) : null;
    public bool DevirDuzeltilebilir => Devir?.Duzeltilebilir == true;
    /// <summary>Eski borç devri satırı: iptal edilmez, "Devri düzelt" ile değiştirilir (devir okunduysa bilinir).</summary>
    public bool DevirSatiri(HarcamaSatiri satir) => Devir?.HarcamaId is { } id && satir.Veri.Id == id;
    public string? GecisOneriMetni => GecisOnerilenTutar is { } oneri ? $"Önerilen tutarla ({Bicim.Tl(oneri)} ₺) yeniden önizle" : null;
    partial void OnSeciliChanged(KartTakipDto? value) { foreach (var p in new[] { nameof(KartSecili), nameof(YeniKart), nameof(YeniTakip), nameof(EskiTakip), nameof(KartOzeti), nameof(KanalBorcOzeti), nameof(GecisKaydi), nameof(GecisUyarisi), nameof(GecisUyarisiTehlikeli) }) OnPropertyChanged(p); }
    partial void OnOncedenSayilanChanged(decimal value) { if (!_oncedenSayilanOneriliyor) _oncedenSayilanElle = true; GecisGecersizKil(); }
    partial void OnGecisKalanBorcChanged(decimal value)
    {
        GecisGecersizKil();
        if (!_oncedenSayilanElle && Secili is { } kart && ParaAyristirici.GecerliMi(value))
            OncedenSayilanOner(Math.Max(0, Math.Min(value, kart.Borc)));
    }
    partial void OnGecisTarihiChanged(DateTime value) => GecisGecersizKil();
    partial void OnGecisAciklamaChanged(string value) => GecisGecersizKil();
    /// <summary>Önizlemeden sonra geçiş girdisi (tarih, kalan borç, K, paylar, açıklama) değişince gösterilen önizleme,
    /// engel metni, öneri ve onay eski girdiye aittir: hepsi kalkar, onay düğmesi yeni önizlemeye kadar kapanır.</summary>
    private void GecisGecersizKil()
    {
        if (_gecisOnizlemesi.Var || GecisOnizleme is not null || GecisEngeli is not null || GecisOnerilenTutar is not null || GecisOnay)
            GecisDurumu(null, null);
    }
    private void OncedenSayilanOner(decimal tutar)
    {
        _oncedenSayilanOneriliyor = true;
        try
        { OncedenSayilan = tutar; }
        finally { _oncedenSayilanOneriliyor = false; }
    }
    /// <summary>Gösterilen geçiş önizlemesi (metin, engel, öneri); metin yoksa önizleme de kalkar. Onay her durumda kalkar.</summary>
    private void GecisDurumu(string? onizleme, string? engel, decimal? oneri = null)
    {
        if (onizleme is null)
            _gecisOnizlemesi.Temizle();
        GecisOnizleme = onizleme;
        GecisEngeli = engel;
        GecisOnerilenTutar = oneri;
        GecisOnay = false;
        OnPropertyChanged(nameof(GecisOnaylanabilir));
        GecisiOnaylaCommand.NotifyCanExecuteChanged();
    }

    public bool IdIleSec(int id)
    {
        if (Auth.AktifRol == Rol.Alici)
            return false;
        var satir = Kartlar.FirstOrDefault(k => k.Veri.Id == id);
        if (satir is null)
        { SayfaHatasiYaz("Kart bulunamadı. Listeyi yenileyip tekrar deneyin."); return false; }
        Sec(satir);
        return true;
    }

    /// <summary>Kartlar ve kanallar; hata son başarılı listeyi silmez, eski işaretler (tasarım 2026-10-02 §3).</summary>
    public Task YukleAsync()
    {
        SonVeriyiGoster();
        return VeriYukleAsync(async n =>
        {
            HataKaynagi = KartFormu.Yok;
            var kanallar = await finans.KanallarAsync();
            var kartlar = await api.TakipKartlarAsync();
            if (!Gecerli(n))
                return;
            Yansit(kanallar, kartlar);
            Tamamlandi("", (kanallar, kartlar));
        });
    }

    /// <summary>Son veri önbelleğinden (yeniden kurulan sayfa, H-1) kartlar ve en son açık olan kart gösterilir.</summary>
    public override bool SonVeriyiGoster()
    {
        if (!OnbellektenUygula<(IReadOnlyList<KanalDto>, IReadOnlyList<KartTakipDto>)>("", v => Yansit(v.Item1, v.Item2)))
            return false;
        if (Secili is null && OnbellektenOku<int>(AcikKartAnahtari, out var id) && Kartlar.FirstOrDefault(k => k.Veri.Id == id) is { } satir)
            Sec(satir);
        return true;
    }

    private const string AcikKartAnahtari = "acik";

    private void Yansit(IReadOnlyList<KanalDto> kanallar, IReadOnlyList<KartTakipDto> kartlar)
    {
        TakipMetni.Doldur(Kanallar, kanallar);
        TakipMetni.Doldur(Kartlar, kartlar.Select(k => new KartTakipSatiri(k, _zaman)));
        if (Secili is { } eski)
        { var mevcut = kartlar.FirstOrDefault(k => k.Id == eski.Id); if (mevcut is not null) Sec(new(mevcut, _zaman), yenileme: true); else Yeni(); }
    }
    // [RelayCommand] kasıtlı olarak yok: arayüz KutuSecCommand'ı kullanır (KartTakipViewModel.Gorunum.cs), bu metodu çağırır.
    // internal: testler doğrudan çağırır (KutuSec'in "açıksa kapat" devrik mantığı test niyetini bozar).
    internal void Sec(KartTakipSatiri satir) => Sec(satir, yenileme: false);

    /// <param name="yenileme">Liste yenilemesinde aynı kartın yeniden seçilmesi: açık formda yazılanlar ezilmez (kart bilgileri
    /// formu açıksa kart alanları yazılmaz; ödemenin ekstre seçimi, harcama payları ve iade kaynağı yenilenen listede hâlâ varsa
    /// korunur; masraf formunun alanları korunur, ekstresi ve düzenlenen ekstre yenilenen listede hâlâ varsa kimlikle yeniden
    /// eşlenir, Ö-3). Ödeme ve masraf önizlemesi yine bayatlar.</param>
    private void Sec(KartTakipSatiri satir, bool yenileme)
    {
        var ayniKart = yenileme && Secili?.Id == satir.Veri.Id;
        var (odemeEkstresi, iadeKaynagi) = (OdemeEkstresi?.Veri.Id, IadeKaynagi?.Veri.Id);
        var (masrafEkstresi, duzenlenenEkstre) = (MasrafEkstresi?.Veri.Id, DuzenlenenEkstre?.Veri.Id);
        if (ayniKart)
            MasrafOnizlemesiniKaldir();
        else
            MasrafTemizle();
        HarcamaBenzerlik.Temizle();
        OdemeBenzerlik.Temizle();
        // Başka karta geçişte önceki kartın (ya da yeni kart formunun) yazılmış alanları taşınmaz; aynı kartın yeniden
        // seçilmesi (liste yenilemesi) yazılmakta olan formu korur.
        if (Secili?.Id != satir.Veri.Id)
            KartFormlariniTemizle();
        if (!ayniKart)
            IzleriKapat(); // Kart değişimi: önceki kartın formlarında yazılanlar bu karta ait değildi (görev 14-19 incelemesi).
        Secili = satir.Veri;
        if (!ayniKart || AcikForm != KartFormu.KartBilgisi)
        {
            Ad = Secili.Ad;
            Limit = Secili.Limit;
            KesimGunu = Secili.KesimGunu;
            SonOdemeGunu = Secili.SonOdemeGunu;
        }
        AcilisBorc = 0; // açılış borcu yalnız yeni kartta girilir
        _oncedenSayilanElle = false;
        GecisKalanBorc = Secili.Borc;
        OncedenSayilanOner(Math.Max(0, Secili.Borc));
        GecisDurumu(null, null);
        OdemeOnizlemesiniKaldir();
        OdemeEkstresi = null;
        if (!ayniKart)
        {
            DuzenlenenEkstre = null;
            HarcamaPaylari.Clear();
        }
        GecisPaylari.Clear();
        IadeKaynagi = null;
        DetaylariYansit();
        if (ayniKart)
        {
            OdemeEkstresi = Ekstreler.FirstOrDefault(e => e.Veri.Id == odemeEkstresi);
            IadeKaynagi = IadeKaynaklari.FirstOrDefault(h => h.Veri.Id == iadeKaynagi);
            MasrafEkstresi = MasrafEkstreleri.FirstOrDefault(e => e.Veri.Id == masrafEkstresi);
            // Ekstre listede yoksa null olur ve ekstre formu kapanır (OnDuzenlenenEkstreChanged).
            DuzenlenenEkstre = Ekstreler.FirstOrDefault(e => e.Veri.Id == duzenlenenEkstre);
        }
    }
    // [RelayCommand] kasıtlı olarak yok: arayüz YeniKartAcCommand'ı kullanır (KartTakipViewModel.Gorunum.cs), bu metodu
    // çağırır. internal: testler doğrudan çağırır (YeniKartAc formu da açar; testler yalnız alan sıfırlamasıyla ilgilenir).
    internal void Yeni()
    {
        MasrafTemizle();
        HarcamaBenzerlik.Temizle();
        OdemeBenzerlik.Temizle();
        Secili = null;
        IzleriKapat(); // Kart değişimi: önceki kartın formlarında yazılanlar bu karta ait değildi (görev 14-19 incelemesi).
        Ad = "";
        Limit = AcilisBorc = 0;
        AcilisTarihi = DateTime.Today;
        KesimGunu = 1;
        SonOdemeGunu = 10;
        AcilisPaylari.Clear();
        HarcamaPaylari.Clear();
        GecisPaylari.Clear();
        Ekstreler.Clear();
        OdemeSecenekleriniKur();
        MasrafEkstreleri.Clear();
        Harcamalar.Clear();
        IadeKaynaklari.Clear();
        IadeKaynagi = null;
        Odemeler.Clear();
        OdemeOnizlemesiniKaldir();
        DuzenlenenEkstre = null;
        GecisDurumu(null, null);
        DevirTemizle();
    }
    /// <summary>Karta özel form alanları: açılış (yalnız yeni kartta görünür), harcama, ödeme, ekstre, iptal/durum
    /// gerekçesi ve geçiş girdileri. Tekrar anahtarları sıfırlanmaz: kart başına tutulurlar (<see cref="KayitBasinaTekrarAnahtari"/>)
    /// ve gövde kartın kimliğini taşır; başka kartın isteği kendi anahtarını alır, yanıtı belirsiz kalan istek karta dönülüp
    /// aynı bilgilerle yeniden gönderilince aynı anahtarla gider (sunucu ikinci kez işlemez).</summary>
    private void KartFormlariniTemizle()
    {
        AcilisPaylari.Clear();
        AcilisBorc = 0;
        AcilisTarihi = DateTime.Today;
        HarcamaTutari = 0;
        HarcamaAciklama = "";
        TaksitSayisi = 1;
        IlkKesimVar = false;
        IlkKesimTarihi = DateTime.Today;
        OdemeTutari = 0;
        OdemeNotu = "";
        OdemeTarihi = DateTime.Today;
        AsgariVar = false;
        AsgariTutar = 0;
        Gerekce = "";
        GecisAciklama = "";
        OncedenSayilan = 0;
        DevirTemizle();
    }
    /// <summary>Ekstre listesi sırası (KR-03): kalan borcu olan açık ekstreler son ödeme tarihine göre artan (gecikmiş en üstte), kalansız
    /// kapalı ekstreler altında en yeni kesim önce.</summary>
    internal static IEnumerable<KartEkstreDto> EkstreSirasi(IEnumerable<KartEkstreDto> ekstreler)
        => ekstreler.Where(e => e.Kalan > 0).OrderBy(e => e.SonOdemeTarihi).ThenBy(e => e.KesimTarihi)
            .Concat(ekstreler.Where(e => e.Kalan <= 0).OrderByDescending(e => e.KesimTarihi));
    private void DetaylariYansit()
    {
        TakipMetni.Doldur(Ekstreler, EkstreSirasi(Secili?.Ekstreler ?? Array.Empty<KartEkstreDto>()).Select(e => new EkstreSatiri(e, _zaman)));
        OdemeSecenekleriniKur();
        TakipMetni.Doldur(MasrafEkstreleri, Ekstreler.Where(e => e.Veri.Kalan > 0 && e.Veri.KesimTarihi <= DateOnly.FromDateTime(DateTime.Today)));
        TakipMetni.Doldur(Harcamalar, (Secili?.Harcamalar ?? Array.Empty<KartHarcamaDto>()).OrderByDescending(e => e.Tarih).Select(e => new HarcamaSatiri(e)));
        TakipMetni.Doldur(IadeKaynaklari, Harcamalar.Where(h => !h.Veri.Iptal && h.Veri.Tutar > 0));
        TakipMetni.Doldur(Odemeler, (Secili?.Odemeler ?? Array.Empty<KartTakipOdemeDto>()).OrderByDescending(e => e.Tarih).Select(e => new KartOdemeSatiri(e)));
    }
    private bool Uygula(KartTakipDto sonuc, int n)
    {
        if (!Gecerli(n))
            return false;
        var eski = Kartlar.FirstOrDefault(k => k.Veri.Id == sonuc.Id);
        if (eski is not null)
            Kartlar[Kartlar.IndexOf(eski)] = new(sonuc, _zaman);
        else
            Kartlar.Add(new(sonuc, _zaman));
        Secili = sonuc;
        DetaylariYansit();
        Tamamlandi();
        return true;
    }
    public void PayEkle(ObservableCollection<TakipPayEditor> liste)
    {
        var pay = new TakipPayEditor(Kanallar.ToList());
        if (ReferenceEquals(liste, GecisPaylari))
        {
            // Geçiş payı değişince (satır ekleme/kaldırma dahil) önizleme geçersizdir. Satırlar yalnız burada eklendiği
            // için liste izlemesi ilk eklemede kurulur.
            if (!_gecisPaylariIzleniyor)
            { _gecisPaylariIzleniyor = true; GecisPaylari.CollectionChanged += (_, _) => GecisGecersizKil(); }
            pay.PropertyChanged += (_, _) => GecisGecersizKil();
        }
        liste.Add(pay);
    }
    /// <summary>Kart bilgileri formunun ön doğrulaması (tasarım 2026-10-02 §1; KR-04): her kural kendi alanının altında.</summary>
    private bool KartFormuGecerli(bool yeni)
    {
        var h = KartHatalari;
        h.Denetle(!string.IsNullOrWhiteSpace(Ad), nameof(Ad), "Kart / banka adı boş olamaz.");
        h.Denetle(ParaAyristirici.GecerliMi(Limit), nameof(Limit), ParaAyristirici.GecersizMesaji);
        h.Denetle(Limit >= 0, nameof(Limit), "Limit negatif olamaz.");
        h.Denetle(KesimGunu is >= 1 and <= 31, nameof(KesimGunu), "Kesim günü 1 ile 31 arasında olmalı.");
        h.Denetle(SonOdemeGunu is >= 1 and <= 31, nameof(SonOdemeGunu), "Son ödeme günü 1 ile 31 arasında olmalı.");
        h.Denetle(!yeni || ParaAyristirici.GecerliMi(AcilisBorc), nameof(AcilisBorc), ParaAyristirici.GecersizMesaji);
        return !h.Var;
    }

    [RelayCommand]
    private Task KaydetAsync() => KartFormIsleAsync(KartFormu.KartBilgisi, KartHatalari, async n =>
    {
        // Açılış borcu, tarihi ve dağılımı yalnız yeni kartta girilir ve okunur (bölüm yalnız YeniKart iken görünür); sunucu
        // güncellemede bu alanları yok sayar. Mevcut kartta görünmeyen bir açılış satırı kaydı reddettirmez.
        var yeni = Secili is null;
        if (!EditorMu || !KartFormuGecerli(yeni))
            return;
        var g = yeni
            ? new KartTakipYaz(Guid.Empty, 0, Ad.Trim(), Limit, KesimGunu, SonOdemeGunu, DateOnly.FromDateTime(AcilisTarihi), AcilisBorc, TakipMetni.Paylar(AcilisPaylari))
            : new KartTakipYaz(Guid.Empty, Secili!.Surum, Ad.Trim(), Limit, KesimGunu, SonOdemeGunu, Secili.TakipBaslangic ?? DateOnly.FromDateTime(AcilisTarihi), 0, Array.Empty<KanalPayYaz>());
        g = g with { IstekId = _kayit.Al(new { Id = Secili?.Id, g }) };
        if (Uygula(await api.TakipKartKaydetAsync(Secili?.Id, g), n))
        { _kayit.Temizle(); FormuKapat(KartFormu.KartBilgisi); Mesaj = "Kart kaydedildi."; }
    });

    /// <summary>Kart formunun kaydı (tasarım 2026-10-02 §1): tekil işlem, başlarken formun hataları kalkar, bitince hata varsa ilk
    /// hatalı alana kaydırılır. Hata işlem sürerken form hâlâ açıksa formun içine, form kapandıysa ya da başka form açıldıysa sayfa
    /// başına yazılır (önceki form hata kaynağı kuralı).</summary>
    private Task KartFormIsleAsync(KartFormu kaynak, AlanHatalari form, Func<int, Task> islem) => YurutAsync(async n =>
    {
        HataKaynagi = kaynak;
        form.Temizle();
        await islem(n);
        if (Gecerli(n))
            form.GosterIste();
    }, hataIsle: hata =>
    {
        if (AcikForm != kaynak)
        {
            SayfaHatasiYaz(HataMesaji(hata));
            return;
        }
        FormHatasiniYaz(form, hata);
        form.GosterIste();
    });

    /// <summary>Gösterilen ödeme önizlemesi ve "Onayla ve kaydet" kalkar: önizlemeden sonra tutar, tarih, ekstre ya da not değişti
    /// (KR-01; önizleme yeniden istenir).</summary>
    private void OdemeOnizlemesiniKaldir()
    {
        _odemeOnizlemesi.Temizle();
        OdemeOnizleme = null;
        OdemeOnizlemeGuncel = false;
    }

    partial void OnOdemeTutariChanged(decimal value) => OdemeOnizlemesiniKaldir();
    partial void OnOdemeTarihiChanged(DateTime value) => OdemeOnizlemesiniKaldir();
    partial void OnOdemeEkstresiChanged(EkstreSatiri? value)
    {
        OdemeOnizlemesiniKaldir();
        if (OdemeEkstreSecenekleri.FirstOrDefault(s => s.Ekstre == value) is { } secenek)
            OdemeSecimi = secenek;
        OdemeKalaniYansit();
    }
    partial void OnOdemeSecimiChanged(OdemeEkstreSecenegi? value)
    {
        if (value is not null)
            OdemeEkstresi = value.Ekstre;
    }

    /// <summary>Seçimin kalan borcu: "En eski açık ekstreler" seçiliyken açık ekstrelerin kalanlarının toplamı, bir ekstre
    /// seçiliyken onun kalanı. Ödeme formunda tutarın altında "Kalan borç X ₺ · doldur" olarak görünür.</summary>
    public decimal OdemeKalanBorc => OdemeEkstresi is { } e ? Math.Max(0, e.Veri.Kalan) : Ekstreler.Where(x => x.Veri.Kalan > 0).Sum(x => x.Veri.Kalan);
    public bool OdemeKalanVar => OdemeKalanBorc > 0;
    public string OdemeKalanMetni => $"Kalan borç {Bicim.TlSimgeli(OdemeKalanBorc)}";
    /// <summary>"doldur": tutar alanını seçimin kalan borcuna eşitler (önizleme eskir, yeniden kontrol gerekir).</summary>
    [RelayCommand(CanExecute = nameof(OdemeKalanVar))]
    private void OdemeKalaniDoldur() => OdemeTutari = OdemeKalanBorc;
    private void OdemeKalaniYansit()
    {
        OnPropertyChanged(nameof(OdemeKalanBorc));
        OnPropertyChanged(nameof(OdemeKalanVar));
        OnPropertyChanged(nameof(OdemeKalanMetni));
        OdemeKalaniDoldurCommand.NotifyCanExecuteChanged();
    }
    /// <summary>Ekstre listesi değişince seçenekler yeniden kurulur; seçili ekstre yeni listedeki karşılığına bağlanır (kimlikle),
    /// listede yoksa "En eski açık ekstreler"e döner.</summary>
    private void OdemeSecenekleriniKur()
    {
        TakipMetni.Doldur(OdemeEkstreSecenekleri, Ekstreler.Select(e => new OdemeEkstreSecenegi(e)).Prepend(EnEskiSecenek));
        OdemeEkstresi = OdemeEkstresi is { } secili ? Ekstreler.FirstOrDefault(e => e.Veri.Id == secili.Veri.Id) : null;
        OdemeSecimi = OdemeEkstreSecenekleri.FirstOrDefault(s => s.Ekstre == OdemeEkstresi) ?? EnEskiSecenek;
        OnPropertyChanged(nameof(OdemeSecimi));   // seçenekler yenilenince seçici seçimini bırakır: bağı yeniden it
        OdemeKalaniYansit();
    }
    partial void OnOdemeNotuChanged(string value) => OdemeOnizlemesiniKaldir();

    /// <summary>Ödeme formunun ön doğrulaması: kontrol ve kayıt aynı kuralı uygular.</summary>
    private bool OdemeFormuGecerli()
    {
        var h = OdemeHatalari;
        h.Denetle(ParaAyristirici.GecerliMi(OdemeTutari), nameof(OdemeTutari), ParaAyristirici.GecersizMesaji);
        h.Denetle(OdemeTutari > 0, nameof(OdemeTutari), "Tutar sıfırdan büyük olmalı.");
        return !h.Var;
    }
    [RelayCommand]
    private Task HarcamaKaydetAsync() => YurutAsync(KartFormu.Harcama, async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: true } kart)
            return;
        if (!ParaAyristirici.GecerliMi(HarcamaTutari))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        if (string.IsNullOrWhiteSpace(HarcamaAciklama) || HarcamaTutari == 0 || TaksitSayisi is < 1 or > 60 || (HarcamaTutari < 0 && TaksitSayisi != 1))
        { Hata = "Açıklama ve tutar girin; iade eksi tutarlı tek taksit olmalıdır."; return; }
        if (IadeGirisi && (IadeKaynagi is null || !IadeKaynaklari.Any(h => h.Veri.Id == IadeKaynagi.Veri.Id)))
        { Hata = "İade edilen pozitif harcamayı seçin; kanal payları bu harcamadan alınır."; return; }
        var g = new KartHarcamaYaz(Guid.Empty, kart.Surum, DateOnly.FromDateTime(HarcamaTarihi), HarcamaAciklama.Trim(), HarcamaTutari, TaksitSayisi, IlkKesimVar ? DateOnly.FromDateTime(IlkKesimTarihi) : null, IadeGirisi ? Array.Empty<KanalPayYaz>() : TakipMetni.Paylar(HarcamaPaylari), IadeGirisi ? IadeKaynagi!.Veri.Id : null);
        g = g with { IstekId = _harcama.Al(kart.Id, new { kart.Id, g }) };
        if (!await HarcamaBenzerlik.DevamEdilebilirAsync(new(BenzerAramaTurleri.KartHarcama, g.Tarih, g.Tutar, kart.Id), new { kart.Id, g }, () => Gecerli(n) && Secili?.Id == kart.Id))
            return;
        if (Uygula(await api.TakipHarcamaKaydetAsync(kart.Id, g), n))
        { _harcama.Temizle(kart.Id); HarcamaBenzerlik.Temizle(); HarcamaTutari = 0; HarcamaAciklama = ""; HarcamaPaylari.Clear(); FormuKapat(KartFormu.Harcama); Mesaj = "Kart hareketi kaydedildi. Henüz kasa çıkışı oluşmadı."; }
    });
    [RelayCommand] private async Task HarcamayiAyriKaydetAsync() { if (HarcamaBenzerlik.Onayla()) await HarcamaKaydetAsync(); }
    private KartTakipOdemeYaz OdemeGovde()
    {
        ParaAyristirici.Dogrula(OdemeTutari);
        var g = new KartTakipOdemeYaz(Guid.Empty, Secili!.Surum, DateOnly.FromDateTime(OdemeTarihi), OdemeTutari, OdemeEkstresi?.Veri.Id, OdemeNotu);
        return g with { IstekId = _odeme.Al(Secili.Id, new { Secili.Id, g }) };
    }
    /// <summary>"Ödemeyi kontrol et" (KR-01): eksik alan önce alanın altında söylenir; alanlar tamsa kanal payları önizlenir ve
    /// "Onayla ve kaydet" belirir (<see cref="OdemeOnizlemeGuncel"/>).</summary>
    [RelayCommand]
    private Task OdemeOnizleAsync() => KartFormIsleAsync(KartFormu.Odeme, OdemeHatalari, async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: true } kart)
            return;
        OdemeOnizlemesiniKaldir();
        if (!OdemeFormuGecerli())
            return;
        if (!await _odemeOnizlemesi.IsteAsync(OdemeGovde, g => api.TakipOdemeOnizlemeAsync(kart.Id, g), () => Gecerli(n) && Secili?.Id == kart.Id))
            return;
        var sonuc = _odemeOnizlemesi.Onizleme!;
        OdemeOnizleme = $"Kasa çıkışı: {Bicim.Tl(sonuc.KasaEtkisi)} ₺\n{TakipMetni.Paylar(sonuc.Dagilimlar)}\n" + string.Join(" · ", sonuc.Ekstreler.Select(e => $"Ekstre #{e.EkstreId}: {Bicim.Tl(e.Tutar)} ₺"));
        OdemeOnizlemeGuncel = true;
    });

    /// <summary>"Onayla ve kaydet": yalnız güncel önizleme varken çalışır (önizleme bayatsa düğme kapalıdır; sunucu kuralı aynıdır).</summary>
    [RelayCommand(CanExecute = nameof(OdemeOnizlemeGuncel))]
    private Task OdemeKaydetAsync() => KartFormIsleAsync(KartFormu.Odeme, OdemeHatalari, async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: true } kart || !OdemeFormuGecerli())
            return;
        var g = OdemeGovde();
        if (!_odemeOnizlemesi.Gecerli(g))
        { OdemeHatalari.Genel = "Önce “Ödemeyi kontrol et” ile güncel önizlemeyi alın."; return; }
        if (!await OdemeBenzerlik.DevamEdilebilirAsync(new(BenzerAramaTurleri.KartOdeme, g.Tarih, g.Tutar, kart.Id), new { kart.Id, g }, () => Gecerli(n) && Secili?.Id == kart.Id))
            return;
        if (Uygula(await api.TakipOdemeKaydetAsync(kart.Id, g), n))
        { _odeme.Temizle(kart.Id); OdemeBenzerlik.Temizle(); OdemeOnizlemesiniKaldir(); OdemeTutari = 0; OdemeNotu = ""; FormuKapat(KartFormu.Odeme); Mesaj = "Kart ödemesi kaydedildi; kasa etkisi bir kez işlendi."; }
    });
    [RelayCommand] private async Task OdemeyiAyriKaydetAsync() { if (OdemeBenzerlik.Onayla()) await OdemeKaydetAsync(); }
    [RelayCommand]
    private void EkstreSec(EkstreSatiri satir)
    {
        // Ekstre bilgisi yalnız editörde ve yeni takipteki kartta düzenlenir; izleyicide ya da eski takipte seçim de olmaz.
        if (!EditorMu || !YeniTakip)
            return;
        DuzenlenenEkstre = satir;
        EkstreSonOdeme = satir.Veri.SonOdemeTarihi.ToDateTime(TimeOnly.MinValue);
        AsgariVar = satir.Veri.AsgariOdeme is not null;
        AsgariTutar = satir.Veri.AsgariOdeme ?? 0;
        FormAc(KartFormu.Ekstre);
    }
    [RelayCommand]
    private Task EkstreKaydetAsync() => YurutAsync(KartFormu.Ekstre, async n =>
    {
        if (!EditorMu || Secili is null || DuzenlenenEkstre is not { } ekstre)
            return;
        if (!GerekceVar())
            return;
        if (AsgariVar && !ParaAyristirici.GecerliMi(AsgariTutar))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        var g = new KartEkstreYaz(Guid.Empty, Secili.Surum, DateOnly.FromDateTime(EkstreSonOdeme), AsgariVar ? AsgariTutar : null, Gerekce.Trim());
        g = g with { IstekId = _ekstre.Al(Secili.Id, new { Secili.Id, EkstreId = DuzenlenenEkstre.Veri.Id, g }) };
        if (Uygula(await api.TakipEkstreKaydetAsync(Secili.Id, DuzenlenenEkstre.Veri.Id, g), n))
        {
            _ekstre.Temizle(Secili.Id);
            // Kayıt sürerken başka ekstre seçildiyse onun formu açık kalır.
            if (ReferenceEquals(DuzenlenenEkstre, ekstre))
            {
                DuzenlenenEkstre = null;
                FormuKapat(KartFormu.Ekstre);
            }
            Mesaj = "Ekstre bilgisi kaydedildi.";
        }
    });
    private bool GerekceVar() { if (!string.IsNullOrWhiteSpace(Gerekce)) return true; Hata = "İşlem gerekçesini yazın."; return false; }
    public Task OdemeIptalAsync(KartOdemeSatiri satir)
    {
        if (satir.Veri.EkstreKayitId is not null)
        { SayfaHatasiYaz("Bu ödeme Ekstre İçe Aktar bölümünden gerekçeyle iptal edilir."); return Task.CompletedTask; }
        if (satir.AvansDagitimi)
        { SayfaHatasiYaz("Kilitli avans dağıtımı ayrıca iptal edilemez; gerekirse avansı yatıran ödemeyi (dönemi açıksa) iptal edin."); return Task.CompletedTask; }
        return IptalAsync(satir.Veri.Id, false);
    }
    public Task HarcamaIptalAsync(HarcamaSatiri satir)
    {
        if (satir.Veri.EkstreKayitId is not null)
        { SayfaHatasiYaz("Bu hareket Ekstre İçe Aktar bölümünden gerekçeyle iptal edilir."); return Task.CompletedTask; }
        if (DevirSatiri(satir))
        { SayfaHatasiYaz("Eski borç devri iptal edilmez; \"Eski borç devri\" bölümünden gerekçeyle düzeltin."); return Task.CompletedTask; }
        return IptalAsync(satir.Veri.Id, true);
    }
    private Task IptalAsync(int id, bool harcama) => YurutAsync(KartFormu.Yok, async n =>
    {
        if (!EditorMu || Secili is null || !GerekceVar())
            return;
        var g = new TakipIptalYaz(Guid.Empty, Secili.Surum, Gerekce.Trim());
        g = g with { IstekId = _iptal.Al(Secili.Id, new { Secili.Id, KayitId = id, harcama, g }) };
        var sonuc = harcama ? await api.TakipHarcamaIptalAsync(Secili.Id, id, g) : await api.TakipOdemeIptalAsync(Secili.Id, id, g);
        if (Uygula(sonuc, n))
        { _iptal.Temizle(sonuc.Id); Mesaj = "İptal kaydedildi; geçmiş korundu."; }
    });
    public Task DurumDegistirAsync() => YurutAsync(KartFormu.KartBilgisi, async n =>
    {
        if (!EditorMu || Secili is null || !GerekceVar())
            return;
        var g = new TakipDurumYaz(Guid.Empty, Secili.Surum, !Secili.Aktif, Gerekce.Trim());
        g = g with { IstekId = _durum.Al(Secili.Id, new { Secili.Id, g }) };
        if (Uygula(await api.TakipKartDurumAsync(Secili.Id, g), n))
        { _durum.Temizle(Secili.Id); FormuKapat(KartFormu.KartBilgisi); Mesaj = "Kartın kullanım durumu değiştirildi; geçmiş korundu."; }
    });
    /// <summary>Onay penceresinde adı geçen takipteki kartı siler (docs/specs/2026-11-30-kredi-karti-silme.md): kart, açılış borcu,
    /// ekstreleri ve iptal edilmiş hareketleri kalkar, gerekçe denetim kaydına yazılır. <paramref name="kart"/> pencere açılmadan
    /// yakalanır; pencere açıkken seçim değiştiyse (bildirim başka kartı açtı) silinmez. Sunucu reddederse (etkin hareket, kilitli ay,
    /// sürüm) kart kalır ve ileti ne yapılacağını söyler; yeniden deneme aynı istek kimliğini kullanır.</summary>
    public Task SilAsync(KartTakipDto kart, string gerekce, int onayOturumu) => YurutAsync(KartFormu.KartBilgisi, async n =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (Secili?.Id != kart.Id)
        { Hata = "Seçili kart değişti. Silmek istediğiniz kartı yeniden seçip tekrar deneyin."; return; }
        if (!kart.YeniTakip)
        { Hata = "Bu kart yeni takipte değil; eski kartlar bu ekrandan silinmez."; return; }
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Silme nedenini yazın."; return; }
        var g = new KartSilYaz(Guid.Empty, kart.Surum, gerekce.Trim());
        g = g with { IstekId = _sil.Al(kart.Id, new { kart.Id, g }) };
        await api.TakipKartSilAsync(kart.Id, g);
        if (!Gecerli(n))
            return;
        _sil.Temizle(kart.Id);
        if (Kartlar.FirstOrDefault(k => k.Veri.Id == kart.Id) is { } satir)
            Kartlar.Remove(satir);
        // Seçim kalkınca açık form kapanır ve önceki ileti silinir (OnSeciliChanged); ileti ondan sonra yazılır.
        if (Secili?.Id == kart.Id)
            Yeni();
        Mesaj = "Kart silindi.";
    });
    private KartGecisYaz GecisGovde()
    {
        ParaAyristirici.Dogrula(GecisKalanBorc, OncedenSayilan);
        var g = new KartGecisYaz(Guid.Empty, Secili!.Surum, DateOnly.FromDateTime(GecisTarihi), GecisKalanBorc, OncedenSayilan, TakipMetni.Paylar(GecisPaylari), GecisAciklama.Trim(), false);
        return g with { IstekId = _gecis.Al(Secili.Id, new { Secili.Id, g }) };
    }
    [RelayCommand]
    private Task GecisOnizleAsync() => YurutAsync(KartFormu.Gecis, async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: false } kart)
            return;
        GecisDurumu(null, null);
        if (!await _gecisOnizlemesi.IsteAsync(GecisGovde, g => api.TakipKartGecisOnizlemeAsync(kart.Id, g), () => Gecerli(n) && Secili?.Id == kart.Id))
            return;
        var sonuc = _gecisOnizlemesi.Onizleme!;
        // Gösterilen ve onaylanacak önizleme alandaki tutarındır; sunucu farklı tutar önerirse yalnız teklif edilir.
        var oneri = sonuc.OnerilenKasadaSayilanTutar is { } o && o != _gecisOnizlemesi.Govde!.KasadaOncedenSayilanTutar ? o : (decimal?)null;
        GecisDurumu(TakipMetni.Gecis(sonuc), sonuc.KabulEdilebilir ? null : TakipMetni.GecisEngeli(sonuc), oneri);
    });
    /// <summary>Önerilen tutarı alana yazar ve yeniden önizler; alan artık elle girilmiş sayılır (web countedEdited).</summary>
    [RelayCommand(CanExecute = nameof(GecisOneriVar))]
    private Task OnerilenleGecisOnizleAsync()
    {
        if (GecisOnerilenTutar is not { } oneri)
            return Task.CompletedTask;
        OncedenSayilan = oneri;
        return GecisOnizleAsync();
    }
    [RelayCommand(CanExecute = nameof(GecisOnaylanabilir))]
    private Task GecisiOnaylaAsync() => YurutAsync(KartFormu.Gecis, async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: false } kart)
            return;
        var g = GecisGovde();
        if (_gecisOnizlemesi.Onizleme is { KabulEdilebilir: false })
        { Hata = GecisEngeli; return; }
        if (!GecisOnay || !_gecisOnizlemesi.Gecerli(g))
        { Hata = "Güncel geçiş önizlemesini inceleyip onay kutusunu işaretleyin."; return; }
        g = g with { Onay = true };
        if (Uygula(await api.TakipKartGecisAsync(kart.Id, g), n))
        { _gecis.Temizle(kart.Id); GecisDurumu(null, null); FormuKapat(KartFormu.Gecis); Mesaj = "Yeni takip açıldı; geçmiş kayıtlar korundu."; }
    });
    // Devir başka karta geçişte (KartFormlariniTemizle) ve düzeltmeden sonra temizlenir; aynı kartın yenilenmesinde korunur.
    private int? _devirKartId;
    private void DevirTemizle() { Devir = null; _devirKartId = null; DevirKalanBorc = DevirOncedenSayilan = 0; DevirAciklama = ""; DevirPaylari.Clear(); }
    /// <summary>Geçişli kartın eski borç devrini ve düzeltme sınırlarını okur; form güncel devirle doldurulur.</summary>
    [RelayCommand]
    private Task DevirYukleAsync() => YurutAsync(KartFormu.KartBilgisi, async n =>
    {
        if (Secili is not { YeniTakip: true, Gecis: not null } kart)
            return;
        var devir = await api.TakipKartDevirAsync(kart.Id);
        if (!Gecerli(n) || Secili?.Id != kart.Id)
            return;
        DevirTemizle();
        _devirKartId = kart.Id;
        Devir = devir;
        DevirKalanBorc = devir.KalanBorc;
        DevirOncedenSayilan = devir.KasadaOncedenSayilanTutar;
        foreach (var pay in devir.Dagilimlar.Where(p => p.KanalId is not null))
        {
            var satir = new TakipPayEditor(Kanallar.ToList()) { Kanal = Kanallar.FirstOrDefault(k => k.Id == pay.KanalId), Tutar = pay.Tutar };
            DevirPaylari.Add(satir);
        }
        DetaylariYansit();
        Tamamlandi();
    });
    /// <summary>Eski borç devrinin gerekçeli düzeltmesi (finance-2): etkin devir iptal edilir, aynı tarihle yeni tutar yazılır.</summary>
    [RelayCommand]
    private Task DevirDuzeltAsync() => YurutAsync(KartFormu.KartBilgisi, async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: true } kart || Devir is not { } devir || _devirKartId != kart.Id)
            return;
        if (!devir.Duzeltilebilir)
        { Hata = devir.Engel ?? "Eski borç devri düzeltilemez."; return; }
        if (!ParaAyristirici.HepsiGecerli(DevirKalanBorc, DevirOncedenSayilan))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        if (string.IsNullOrWhiteSpace(DevirAciklama))
        { Hata = "Devir düzeltmesinin gerekçesini yazın."; return; }
        var g = new KartDevirDuzeltYaz(Guid.Empty, kart.Surum, devir.HarcamaId, DevirKalanBorc, DevirOncedenSayilan, TakipMetni.Paylar(DevirPaylari), DevirAciklama.Trim());
        g = g with { IstekId = _devirDuzelt.Al(kart.Id, new { kart.Id, g }) };
        if (Uygula(await api.TakipKartDevirDuzeltAsync(kart.Id, g), n))
        { _devirDuzelt.Temizle(kart.Id); DevirTemizle(); FormuKapat(KartFormu.KartBilgisi); Mesaj = "Eski borç devri düzeltildi; geçmiş kasa sonuçları korundu."; }
    });
    protected override void OturumTemizle()
    {
        Kartlar.Clear();
        Kanallar.Clear();
        Yeni();
        AcikForm = KartFormu.Yok;
        SeciliSekme = KartSekmesi.Ekstreler;
        HarcamaAciklama = OdemeNotu = Gerekce = GecisAciklama = "";
        HarcamaTutari = OdemeTutari = OncedenSayilan = GecisKalanBorc = 0;
        _oncedenSayilanElle = false;
        _kayit.Temizle();
        foreach (var key in new[] { _harcama, _odeme, _ekstre, _iptal, _durum, _gecis, _devirDuzelt, _sil })
            key.Temizle();
    }
}
