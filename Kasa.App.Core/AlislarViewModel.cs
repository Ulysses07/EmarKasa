using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;
using AlisDagitici = Kasa.Core.AlisDagitici;
using AlisKanalPayi = Kasa.Core.AlisKanalPayi;

namespace Kasa.App.Core;

public partial class AlislarViewModel : OturumluViewModel, IKaydedilmemisForm
{
    private readonly IAlisApi _api;
    private readonly IKasaApi _finans;
    private readonly IAlisOdemeApi? _odemelerApi;
    private readonly IYonetimApi? _yonetim;
    private AlisDto? _secili;
    /// <summary>Sunucunun bağlanabilir gider sayfaları (GET /api/alis/baglanabilir-giderler); bütün gider geçmişi çekilmez.</summary>
    private IReadOnlyList<IslemDto> _giderler = Array.Empty<IslemDto>();
    // Bütün kartların adları: listede olmayan (eski/kapalı) kendi kartını adıyla göstermek için.
    private IReadOnlyDictionary<int, string> _kartAdlari = new Dictionary<int, string>();
    // Yeni takipteki kartlar (yeni kullanıma kapalı olanlar dahil): bu kartlarla girilmiş ödeme kart takibindedir (gap-5).
    private IReadOnlySet<int> _takipliKartlar = new HashSet<int>();
    private bool _yansitiliyor;
    /// <summary>Bağlanabilir giderlerin sonraki sayfa imleci ve onu üreten sorgunun (kırpılmış) arama metni.</summary>
    private string? _giderImleci;
    private string _giderImleciAramasi = "";
    /// <summary>Yeni alış için tekrar anahtarı (appcore-5): zaman aşımından sonra aynı taslağın yeniden gönderimi aynı kimliği
    /// taşır, sunucu ikinci taslak açmaz. Başarıda, yeni formda, başka alışa geçişte ve oturum değişince sıfırlanır.</summary>
    private readonly TekrarAnahtari _olusturAnahtari = new();
    /// <summary>Alış ödemesinin tekrar anahtarı: yanıtı kaybolan ödeme aynı alış ve aynı bilgilerle yeniden gönderilince aynı
    /// kimliği taşır, sunucu ikinci ödeme (ve gider) açmaz. Başarıda (form temizlenir), sunucu reddinde (400/409), başka alışa
    /// geçişte ve oturum değişince sıfırlanır.</summary>
    private readonly TekrarAnahtari _odemeAnahtari = new();
    /// <summary>Alış silmenin tekrar anahtarı: yanıtı kaybolan ya da reddedilen silme aynı alış ve gerekçeyle yeniden denenince aynı
    /// kimliği taşır. Başarıda ve oturum değişince sıfırlanır.</summary>
    private readonly TekrarAnahtari _silAnahtari = new();
    /// <summary>Alıcı hesabı silmenin tekrar anahtarı: yanıtı kaybolan ya da reddedilen silme aynı hesap ve gerekçeyle yeniden
    /// denenince aynı kimliği taşır. Başarıda ve oturum değişince sıfırlanır.</summary>
    private readonly TekrarAnahtari _aliciSilAnahtari = new();

    /// <param name="auth">Model oturum değişimini kendisi alır (appcore-10, <see cref="OturumluViewModel"/>): sayfa kod-arkası
    /// olmadan da bekleyen işler eskir, önceki oturumun verisi kalkar ve rol oturumdan gelir.</param>
    public AlislarViewModel(IAlisApi api, IKasaApi finans, AuthViewModel auth, IAlisOdemeApi? odemelerApi = null, IYonetimApi? yonetim = null, IBenzerKayitApi? benzerlikApi = null) : base(auth)
    {
        _api = api;
        _finans = finans;
        _odemelerApi = odemelerApi;
        _yonetim = yonetim;
        OdemeBenzerlik = new(benzerlikApi ?? finans as IBenzerKayitApi);
        _form = new(() => new
        {
            Tarih,
            Tedarikci,
            AlisNotu,
            Kalemler = Kalemler.Select(k => new { k.Aciklama, k.Tutar, Paylar = k.Dagilimlar.Select(d => new { Kanal = d.Kanal?.Id, d.Tutar }).ToList() }).ToList(),
        });
        Kalemler.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null)
                foreach (AlisKalemEditor k in e.OldItems)
                    k.PropertyChanged -= KalemDegisti;
            if (e.NewItems is not null)
                foreach (AlisKalemEditor k in e.NewItems)
                    k.PropertyChanged += KalemDegisti;
            ToplamlariYenile();
            KirliYap();
        };
        // Yeni oturumdaki gibi boş formla başlar.
        OturumTemizle();
    }

    /// <summary>Alış formunun hataları (tasarım 2026-10-02 §1; AL-01): tarih, tedarikçi ve not alanın altında; kalem kuralları ve
    /// eşlenemeyen sunucu iletileri formun genel hatasında.</summary>
    public AlanHatalari Hatalar { get; } = new();
    protected override IEnumerable<AlanHatalari> Formlar => [Hatalar];

    /// <summary>Yenileme formu korumaz (Ö-4): kabuk kirli formda sorar, otomatik yenilemez.</summary>
    public bool YenilemeFormuKorur => false;

    /// <summary>Sunucunun alış doğrulama alanları (AlisEndpoints.Validate; küçük harf) → formun alanları. Kalem alanları
    /// ("kalemler[0].aciklama") eşlenmez: genel hataya gider.</summary>
    private static readonly Dictionary<string, string> SunucuAlanlari = new()
    {
        ["tarih"] = nameof(Tarih),
        ["tedarikci"] = nameof(Tedarikci),
        ["not"] = nameof(AlisNotu),
    };

    /// <summary>Formun açıldığı andaki değerleri (tarih, tedarikçi, not, kalemler ve payları): kaydedilmemiş değişiklik ölçütü.</summary>
    private readonly KaydedilmemisDegisiklik _form;

    public ObservableCollection<AlisSatiri> Alislar { get; } = new();
    public BenzerKayitKontrolu OdemeBenzerlik { get; }
    public ObservableCollection<AlisKanalDto> Kanallar { get; } = new();
    public ObservableCollection<AlisKalemEditor> Kalemler { get; } = new();
    public ObservableCollection<AlisOdemeSatiri> Odemeler { get; } = new();
    public ObservableCollection<AlisDagilimDto> OdemeOnizleme { get; } = new();
    public ObservableCollection<OdemeKartiSecenegi> OdemeKartlari { get; } = new();
    public ObservableCollection<GiderSecenegi> BaglanabilirGiderler { get; } = new();
    /// <summary>Takipli kartla ödemede bağlanabilecek, gidere bağlı olmayan kart harcamaları (ters sıra: ekstre önce işlenmiş); ilk
    /// seçenek yeni harcamadır (Veri null).</summary>
    public ObservableCollection<KartHarcamasiSecenegi> BaglanabilirKartHarcamalari { get; } = new();
    public ObservableCollection<AliciDto> Alicilar { get; } = new();

    [ObservableProperty] private bool _kaydedilmemisDegisiklikVar;
    [ObservableProperty] private DateTime _tarih = DateTime.Today;
    [ObservableProperty] private string _tedarikci = "";
    [ObservableProperty] private string? _alisNotu;
    [ObservableProperty] private string _iadeNedeni = "";
    [ObservableProperty] private string? _onizlemeAciklamasi;
    [ObservableProperty] private bool _mevcutGiderKullan;
    [ObservableProperty] private GiderSecenegi? _seciliGider;
    [ObservableProperty] private DateTime _odemeTarihi = DateTime.Today;
    [ObservableProperty] private decimal _odemeTutari;
    [ObservableProperty] private OdemeKartiSecenegi? _odemeKarti;
    [ObservableProperty] private KartHarcamasiSecenegi? _seciliKartHarcamasi;
    [ObservableProperty] private string? _odemeNotu;
    /// <summary>Takipli kartla yeni ödemenin taksit sayısı (1–60; gap-coklu-giris-cift-sayim-mutabakat-6) ve isteğe bağlı ilk kesim tarihi.</summary>
    [ObservableProperty] private int _odemeTaksitSayisi = 1;
    [ObservableProperty] private bool _odemeIlkKesimVar;
    [ObservableProperty] private DateTime _odemeIlkKesimTarihi = DateTime.Today;
    /// <summary>Bağlanabilir gider araması: açıklama/not metni; tutar gibi de okunursa o tutardaki giderler de gelir.</summary>
    [ObservableProperty] private string _giderArama = "";
    [ObservableProperty] private bool _dahaFazlaGiderVar;
    [ObservableProperty] private bool _hesaplarAcik;
    [ObservableProperty] private int _aliciId;
    [ObservableProperty] private string _aliciKullanici = "";
    [ObservableProperty] private string _aliciAd = "";
    [ObservableProperty] private string _aliciSifre = "";
    [ObservableProperty] private bool _aliciAktif = true;

    public AlisDto? Secili => _secili;
    public string Baslik => _secili is null ? "Yeni alış" : $"Alış #{_secili.Id}";
    /// <summary>Formun başlığı (tasarım §2): yeni kayıtta "Yeni alış", düzenlenebilir kayıtta "Düzenleniyor: 02.08.2026 · Ege Gıda".</summary>
    public string FormBasligi => _secili is null ? "Yeni alış" : $"Düzenleniyor: {_secili.Tarih:dd.MM.yyyy} · {_secili.Tedarikci}";
    public string KaydetMetni => _secili is null ? "Kaydet" : "Değişikliği kaydet";
    public string Durum => AlisSatiri.DurumAdi(_secili?.Durum ?? AlisDurumlari.Taslak);
    public string KaydiAcan => _secili?.Alici ?? (EditorMu ? "Editör" : "Sizin alışınız");
    public string? EditorNotu => _secili?.EditorNotu;
    public bool KayitVar => _secili is not null;
    public bool Duzenlenebilir => _secili is null || _secili.Durum == AlisDurumlari.Taslak || (EditorMu && _secili.Durum == AlisDurumlari.Incelemede);
    public bool Gonderilebilir => _secili is null || _secili.Durum == AlisDurumlari.Taslak;
    public bool Onaylanabilir => EditorMu && _secili?.Durum == AlisDurumlari.Incelemede;
    public bool IadeEdilebilir => EditorMu && _secili?.Durum is AlisDurumlari.Incelemede or AlisDurumlari.Onaylandi;
    public bool OdemeAlaniGorunur => EditorMu && KayitVar;
    /// <summary>Alış silme alanı (docs/specs/2026-11-30-alis-silme.md): yalnız editörde ve açık kayıtta.</summary>
    public bool SilmeAlaniGorunur => EditorMu && KayitVar;
    /// <summary>"Alışı sil" düğmesi: ödemesi olan alış silinmez (önce ödemeler iptal edilir); o zaman alan bunu söyler.</summary>
    public bool Silinebilir => SilmeAlaniGorunur && _secili!.Odemeler.Count == 0;
    public bool YeniOdemeGirisi => !MevcutGiderKullan;
    /// <summary>Takipli kart seçiliyken ekstreden gelmiş kart harcaması aranabilir.</summary>
    public bool KartHarcamasiBaglanabilir => YeniOdemeGirisi && OdemeKarti?.Id is not null;
    /// <summary>Tarih ve tutar yeni ödemede girilir; mevcut gider ya da kart harcaması bağlanırken onlardan okunur.</summary>
    public bool OdemeAlanlariAcik => YeniOdemeGirisi && SeciliKartHarcamasi?.Veri is null;
    /// <summary>Taksit yalnız takipli kartla YENİ kart harcaması oluşturulurken girilir; mevcut gider ya da ekstreden gelen harcama
    /// bağlanırken plan o kaydındır.</summary>
    public bool TaksitGirilebilir => OdemeAlanlariAcik && OdemeKarti?.Id is not null;
    public decimal Toplam => Kalemler.Sum(k => k.Tutar);
    public decimal Dagitilan => Kalemler.Sum(k => k.Dagilan);
    public decimal Odenen => _secili?.Odenen ?? 0m;
    public decimal Kalan => Toplam - Odenen;
    public decimal DagilimBekleyenTutar => Alislar.SelectMany(a => a.Veri.Odemeler).Where(o => o.DagilimBekliyor).Sum(o => o.Tutar);
    public bool DagilimBekliyor => DagilimBekleyenTutar > 0;
    /// <summary>Geçersiz para metni taşıyan kalem/pay varken toplamlar sayı olarak gösterilmez.</summary>
    public bool TutarlarGecerli => Kalemler.All(k => k.TutarlarGecerli);
    public string DagilimOzeti => TutarlarGecerli ? $"Kalem toplamı {Bicim.Tl(Toplam)} ₺ · kanallara ayrılan {Bicim.Tl(Dagitilan)} ₺" : ParaAyristirici.GecersizGosterim;
    public string OdemeOzeti => TutarlarGecerli ? $"Ödenen {Bicim.Tl(Odenen)} ₺ · kalan {Bicim.Tl(Kalan)} ₺" : ParaAyristirici.GecersizGosterim;
    public string ToplamMetni => TutarlarGecerli ? Bicim.Tl(Toplam) : ParaAyristirici.GecersizGosterim;

    /// <summary>Oturum değişince (taban: bekleyen işler eskir, gösterge, hata ve ileti kalkar) önceki oturumun alışları, alıcıları,
    /// kanalları, formları, tekrar anahtarları ve belgeleri kalkar; ekran yeni oturumun rolüyle boş formla başlar.</summary>
    protected override void OturumTemizle()
    {
        Alislar.Clear();
        Alicilar.Clear();
        Kanallar.Clear();
        Odemeler.Clear();
        BaglanabilirGiderler.Clear();
        OdemeKartlari.Clear();
        BaglanabilirKartHarcamalari.Clear();
        _secili = null;
        _odemeAnahtari.Temizle();
        _giderler = Array.Empty<IslemDto>();
        _kartAdlari = new Dictionary<int, string>();
        _takipliKartlar = new HashSet<int>();
        OdemeBenzerlik.Temizle();
        _giderImleci = null;
        _giderImleciAramasi = "";
        DahaFazlaGiderVar = false;
        GiderArama = "";
        _olusturAnahtari.Temizle();
        _silAnahtari.Temizle();
        _aliciSilAnahtari.Temizle();
        HesaplarAcik = false;
        YeniAlici();
        Belgeler.Clear();
        DuzeltmeHedefleri.Clear();
        _duzeltmeAnahtari.Temizle();
        _iptalAnahtari.Temizle();
        AyirmaPaylari.Clear();
        DuzeltmeTakipli = false;
        HarcamayiKoru = false;
        SilinenBelgeleriGoster = false;
        KaydedilmemisDegisiklikVar = false;
        Yeni();
        OnPropertyChanged(nameof(DagilimBekleyenTutar));
        OnPropertyChanged(nameof(DagilimBekliyor));
    }

    /// <summary>Alışlar, kanallar ve (editörde) kartlar, giderler, alıcılar. Hata son başarılı listeyi silmez, eski işaretler (tasarım
    /// 2026-10-02 §3). Bütün yanıtlar gelmeden ekran değişmez: kart, gider ya da alıcı isteği hata verirse kanallar ve alışlar da
    /// eski kalır (kısmi hata yarım ekran bırakmaz). Yazılmış form, son yükleme hata vermiş (soluk) olsa da sorulmadan silinmez.</summary>
    public Task YukleAsync()
    {
        SonVeriyiGoster();
        return VeriYukleAsync(YukleIcAsync);
    }

    /// <summary>Son başarılı yüklemenin bütün yanıtları (son veri önbelleği, H-1); editör olmayan rolde kart, gider ve alıcı yoktur.</summary>
    private sealed record AlisVerisi(IReadOnlyList<AlisKanalDto> Kanallar, IReadOnlyList<AlisDto> Alislar, IReadOnlyList<KrediKartiDto>? Kartlar,
        BaglanabilirGiderSayfasi? GiderSayfasi, IReadOnlyList<AliciDto>? Alicilar, string GiderArama);

    /// <summary>Son veri önbelleğinden (yeniden kurulan sayfa, H-1) alışlar ve seçenekler gösterilir; form boş açılır.</summary>
    public override bool SonVeriyiGoster() => OnbellektenUygula<AlisVerisi>(GiderArama.Trim(), v => Yansit(v, null));

    private async Task YukleIcAsync(int nesil)
    {
        if (KaydedilmemisDegisiklikVar && GovdeGorunur)
        { KaydetmeUyarisi(); return; }
        VeriHazir = false;
        var oncekiId = _secili?.Id;
        var kanalIsi = _api.AlisKanallariAsync();
        var alisIsi = _api.AlislarAsync();
        await Task.WhenAll(kanalIsi, alisIsi);
        if (!Gecerli(nesil))
            return;
        IReadOnlyList<KrediKartiDto>? kartlar = null;
        BaglanabilirGiderSayfasi? giderSayfasi = null;
        IReadOnlyList<AliciDto>? alicilar = null;
        var giderArama = GiderArama.Trim();
        if (EditorMu)
        {
            var kartIsi = _finans.KrediKartlariAsync();
            var giderIsi = GiderSayfasiAsync(giderArama, null);
            var hesapIsi = _api.AlicilarAsync();
            await Task.WhenAll(kartIsi, giderIsi, hesapIsi);
            if (!Gecerli(nesil))
                return;
            (kartlar, giderSayfasi, alicilar) = (await kartIsi, await giderIsi, await hesapIsi);
        }
        // Bütün yanıtlar geldi: ekran tek seferde güncellenir.
        var veri = new AlisVerisi(await kanalIsi, await alisIsi, kartlar, giderSayfasi, alicilar, giderArama);
        Yansit(veri, oncekiId);
        Tamamlandi(giderArama, veri);
    }

    private void Yansit(AlisVerisi veri, int? oncekiId)
    {
        var (kanallar, alislar, kartlar, giderSayfasi, alicilar, giderArama) = veri;
        Degistir(Kanallar, kanallar);
        Degistir(Alislar, alislar.OrderByDescending(a => a.Tarih).ThenByDescending(a => a.Id).Select(a => new AlisSatiri(a)));
        OdemeKartlari.Clear();
        OdemeKartlari.Add(new(null, "Nakit / banka"));
        Alicilar.Clear();
        _giderler = Array.Empty<IslemDto>();
        _giderImleci = null;
        DahaFazlaGiderVar = false;
        if (kartlar is not null && giderSayfasi is not null && alicilar is not null)
        {
            // K3: yeni ödemede yalnız yeni takipteki, yeni kullanıma açık kartlar seçilir (web paymentCardChoices ile aynı).
            _kartAdlari = kartlar.ToDictionary(k => k.Id, k => k.Ad);
            _takipliKartlar = kartlar.Where(k => k.YeniTakip).Select(k => k.Id).ToHashSet();
            foreach (var kart in kartlar.Where(k => k.YeniTakip && k.Aktif))
                OdemeKartlari.Add(new(kart.Id, kart.Ad));
            GiderSayfasiniUygula(giderSayfasi, giderArama, ekle: false);
            Degistir(Alicilar, alicilar);
        }
        var secili = Alislar.Select(a => a.Veri).FirstOrDefault(a => a.Id == oncekiId);
        if (secili is null)
            Yeni();
        else
            SeciliyiGoster(secili);
        GiderSecenekleriniYenile();
        OnPropertyChanged(nameof(DagilimBekleyenTutar));
        OnPropertyChanged(nameof(DagilimBekliyor));
    }

    [RelayCommand] private Task YenileAsync() => YukleAsync();

    /// <summary>"Kaydı aç": yazılmış değişiklik varsa önce onay sorulur (tasarım §2; "Bırak" seçilirse değişiklikler bırakılır).</summary>
    [RelayCommand]
    private async Task SecAsync(AlisSatiri satir)
    {
        if (Mesgul || !await BirakilabilirAsync(_form) || Mesgul)
            return;
        SeciliyiGoster(satir.Veri);
    }

    /// <summary>"+ Yeni alış": yazılmış değişiklik varsa önce onay sorulur.</summary>
    [RelayCommand]
    private async Task YeniAsync()
    {
        if (Mesgul || !await BirakilabilirAsync(_form) || Mesgul)
            return;
        Yeni();
    }

    /// <summary>Boş yeni alış formu (onay sormaz; yükleme, oturum ve değişiklikleri bırakma çağırır).</summary>
    private void Yeni()
    {
        if (Mesgul && !_yansitiliyor && VeriHazir)
            return;
        BosFormuAc();
    }

    /// <summary>Seçimi bırakıp boş formu açar (silinen alıştan sonra işlem sürerken de; <see cref="Yeni"/> meşgulken açmaz).</summary>
    private void BosFormuAc()
    {
        _yansitiliyor = true;
        _secili = null;
        _olusturAnahtari.Temizle();
        Tarih = DateTime.Today;
        Tedarikci = "";
        AlisNotu = null;
        IadeNedeni = "";
        Belgeler.Clear();
        DuzeltilecekOdeme = null;
        KalemleriTemizle();
        Kalemler.Add(new AlisKalemEditor());
        Odemeler.Clear();
        OdemeFormunuTemizle();
        _yansitiliyor = false;
        FormuAc();
        DurumuYenile();
    }

    /// <summary>Form şimdiki değerleriyle açıldı: kaydedilmemiş değişiklik ve formun hataları kalkar.</summary>
    private void FormuAc()
    {
        _form.Ac();
        KaydedilmemisDegisiklikVar = false;
        Hatalar.Temizle();
    }

    [RelayCommand]
    public void DegisiklikleriBirak()
    {
        if (Mesgul)
            return;
        KaydedilmemisDegisiklikVar = false;
        Hata = null;
        if (_secili is { } alis)
            SeciliyiGoster(alis);
        else
            Yeni();
    }

    private void KaydetmeUyarisi() => Hata = "Kaydedilmemiş değişiklikler var. Önce kaydedin veya ‘Değişiklikleri bırak’ seçeneğini kullanın.";

    private void SeciliyiGoster(AlisDto alis)
    {
        _yansitiliyor = true;
        _secili = alis;
        _olusturAnahtari.Temizle();
        Tarih = alis.Tarih.ToDateTime(TimeOnly.MinValue);
        Tedarikci = alis.Tedarikci;
        AlisNotu = alis.Not;
        Belgeler.Clear();
        DuzeltilecekOdeme = null;
        Degistir(DuzeltmeHedefleri, Alislar.Where(a => a.Veri.Id != alis.Id));
        IadeNedeni = "";
        KalemleriTemizle();
        foreach (var kalem in alis.Kalemler)
        {
            var editor = new AlisKalemEditor { Aciklama = kalem.Aciklama, Tutar = kalem.Tutar };
            foreach (var pay in kalem.Dagilimlar)
            {
                var kanal = Kanallar.FirstOrDefault(k => k.Id == pay.KanalId) ?? new AlisKanalDto(pay.KanalId, pay.Kanal, false);
                var secenekler = Kanallar.Any(k => k.Id == kanal.Id) ? Kanallar.ToList() : Kanallar.Append(kanal).ToList();
                editor.Dagilimlar.Add(new AlisDagilimEditor(secenekler) { Kanal = kanal, Tutar = pay.Tutar });
            }
            Kalemler.Add(editor);
        }
        Degistir(Odemeler, alis.Odemeler.OrderByDescending(o => o.Tarih).Select(o => new AlisOdemeSatiri(o)));
        OdemeFormunuTemizle();
        _yansitiliyor = false;
        FormuAc();
        DurumuYenile();
    }

    private void KalemleriTemizle()
    {
        foreach (var k in Kalemler)
            k.PropertyChanged -= KalemDegisti;
        Kalemler.Clear();
    }

    [RelayCommand] private void KalemEkle() { if (Duzenlenebilir && !Mesgul) Kalemler.Add(new AlisKalemEditor()); }
    [RelayCommand] private void KalemSil(AlisKalemEditor kalem) { if (Duzenlenebilir && !Mesgul) Kalemler.Remove(kalem); }
    [RelayCommand]
    private void DagilimEkle(AlisKalemEditor kalem)
    {
        if (!Duzenlenebilir || Mesgul)
            return;
        var kanal = Kanallar.FirstOrDefault(k => k.Aktif && kalem.Dagilimlar.All(d => d.Kanal?.Id != k.Id));
        kalem.Dagilimlar.Add(new AlisDagilimEditor(Kanallar.ToList()) { Kanal = kanal, Tutar = kalem.TutarlarGecerli ? Math.Max(0, kalem.DagilimFarki) : 0 });
    }
    [RelayCommand]
    private void DagilimSil(AlisDagilimEditor pay)
    {
        if (!Duzenlenebilir || Mesgul)
            return;
        Kalemler.FirstOrDefault(k => k.Dagilimlar.Contains(pay))?.Dagilimlar.Remove(pay);
    }

    [RelayCommand]
    private Task KaydetAsync() => FormIsleAsync(Hatalar, async nesil =>
    {
        if (!Duzenlenebilir || !KaydiDogrula())
            return;
        if (!await KaydetCoreAsync(nesil))
            return;
        Mesaj = "Alış kaydedildi. Dağılım tamamlanınca incelemeye gönderebilirsiniz.";
    }, SunucuAlanlari);

    private async Task<bool> KaydetCoreAsync(int nesil)
    {
        var g = new AlisYaz(_secili?.Surum ?? 0, DateOnly.FromDateTime(Tarih), Tedarikci.Trim(), AlisNotu,
            Kalemler.Select(k => new AlisKalemYaz(k.Aciklama.Trim(), k.Tutar,
                k.Dagilimlar.Select(d => new AlisDagilimYaz(d.Kanal!.Id, d.Tutar)).ToList())).ToList());
        var yanit = _secili is null ? await _api.AlisOlusturAsync(g with { IstekId = _olusturAnahtari.Al(g) }) : await _api.AlisGuncelleAsync(_secili.Id, g);
        return SonucuUygula(yanit, nesil);
    }

    [RelayCommand]
    private Task GonderAsync() => FormIsleAsync(Hatalar, async nesil =>
    {
        if (!Gonderilebilir || !KaydiDogrula())
            return;
        if (!await KaydetCoreAsync(nesil))
            return;
        if (!SonucuUygula(await _api.AlisGonderAsync(_secili!.Id, new(_secili.Surum)), nesil))
            return;
        Mesaj = "Alış incelemeye gönderildi. Editörün kararını buradan takip edebilirsiniz.";
    }, SunucuAlanlari);

    [RelayCommand]
    private Task OnaylaAsync() => FormIsleAsync(Hatalar, async nesil =>
    {
        if (!Onaylanabilir || !KaydiDogrula(tamDagilim: true))
            return;
        if (!await KaydetCoreAsync(nesil))
            return;
        if (!SonucuUygula(await _api.AlisOnaylaAsync(_secili!.Id, new(_secili.Surum)), nesil))
            return;
        Mesaj = "Alış onaylandı. Ödemelerin kanal dağılımı artık raporlara yansır.";
    }, SunucuAlanlari);

    [RelayCommand]
    private Task IadeAsync() => YurutAsync(async nesil =>
    {
        if (!IadeEdilebilir || _secili is null)
            return;
        if (KaydedilmemisDegisiklikVar)
        { KaydetmeUyarisi(); return; }
        if (string.IsNullOrWhiteSpace(IadeNedeni))
        { Hata = "İade nedenini yazın."; return; }
        if (!SonucuUygula(await _api.AlisIadeAsync(_secili.Id, new(_secili.Surum, IadeNedeni.Trim())), nesil))
            return;
        Mesaj = "Alış taslağa iade edildi. Ödemeler korundu; yeniden onaya kadar dağılım bekliyor.";
    });

    /// <summary>Onay penceresinde adı geçen alışı siler (docs/specs/2026-11-30-alis-silme.md): alış, kalemleri, kanal dağılımları ve
    /// belgeleri kalkar, gerekçe denetim kaydına yazılır. <paramref name="alis"/> pencere açılmadan yakalanır; pencere açıkken seçim
    /// değiştiyse (bildirim başka alışı açtı) silinmez. Sunucu reddederse (etkin ödeme, kilitli ay, sürüm) alış kalır; yeniden deneme
    /// aynı istek kimliğini kullanır. Yazılmış form değişiklikleri silinen alışla birlikte bırakılır.</summary>
    public Task SilAsync(AlisDto alis, string gerekce, int onayOturumu) => YurutAsync(async nesil =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (_secili?.Id != alis.Id)
        { Hata = "Seçili alış değişti. Silmek istediğiniz alışı yeniden açıp tekrar deneyin."; return; }
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Silme nedenini yazın."; return; }
        var g = new AlisSilYaz(Guid.Empty, alis.Surum, gerekce.Trim());
        g = g with { IstekId = _silAnahtari.Al(new { alis.Id, g }) };
        await _api.AlisSilAsync(alis.Id, g);
        if (!Gecerli(nesil))
            return;
        _silAnahtari.Temizle();
        if (Alislar.FirstOrDefault(a => a.Veri.Id == alis.Id) is { } satir)
            Alislar.Remove(satir);
        BosFormuAc();
        Mesaj = "Alış silindi.";
    });

    /// <summary>Ön doğrulama (tasarım §1): tedarikçi alanın altında; kalem ve dağılım kuralları formun genel hatasında.</summary>
    private bool KaydiDogrula(bool tamDagilim = false)
    {
        Hatalar.Denetle(!string.IsNullOrWhiteSpace(Tedarikci), nameof(Tedarikci), "Tedarikçi adını yazın.");
        Hatalar.Genel = KalemHatasi(tamDagilim);
        return !Hatalar.Var;
    }

    private string? KalemHatasi(bool tamDagilim)
    {
        if (!TutarlarGecerli)
            return ParaAyristirici.GecersizMesaji;
        if (Kalemler.Count == 0)
            return "En az bir alış kalemi ekleyin.";
        foreach (var k in Kalemler)
        {
            if (string.IsNullOrWhiteSpace(k.Aciklama) || k.Tutar <= 0 || decimal.Round(k.Tutar, 2) != k.Tutar)
                return "Her kaleme açıklama ve sıfırdan büyük, kuruş hassasiyetinde tutar girin.";
            if (k.Dagilimlar.Any(d => d.Kanal is null || d.Tutar <= 0 || decimal.Round(d.Tutar, 2) != d.Tutar))
                return "Her dağılım satırında kanal seçin ve sıfırdan büyük tutar girin; kullanılmayan satırı kaldırın.";
            if (k.Dagilimlar.Select(d => d.Kanal!.Id).Distinct().Count() != k.Dagilimlar.Count)
                return "Bir kalemde aynı kanalı iki kez seçmeyin.";
            if (k.Dagilan > k.Tutar || (tamDagilim && k.Dagilan != k.Tutar))
                return tamDagilim ? "Onay için her kalemin tamamını kanallara dağıtın." : "Kanal payları kalem tutarını aşamaz.";
        }
        return Toplam < Odenen ? "Alış toplamı mevcut ödemelerden küçük olamaz." : null;
    }

    [RelayCommand]
    private Task OdemeKaydetAsync() => YurutAsync(async nesil =>
    {
        if (!EditorMu || _secili is null)
            return;
        if (KaydedilmemisDegisiklikVar)
        { Hata = "Ödeme eklemeden önce alıştaki değişiklikleri kaydedin."; return; }
        if (MevcutGiderKullan && SeciliGider is null)
        { Hata = "Bağlanacak mevcut gideri seçin."; return; }
        if (!ParaAyristirici.GecerliMi(OdemeTutari))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        if (OdemeTutari <= 0 || decimal.Round(OdemeTutari, 2) != OdemeTutari || OdemeTutari > _secili.Kalan)
        { Hata = "Ödeme sıfırdan büyük, kuruş hassasiyetinde ve kalan tutarı aşmayacak şekilde olmalıdır."; return; }
        // Ekstreden gelmiş kart harcaması (ters sıra): ödeme ona bağlanır; tarih, tutar ve kart harcamanınkidir.
        var kartHarcamasi = MevcutGiderKullan ? null : SeciliKartHarcamasi?.Veri;
        if (kartHarcamasi is not null && (kartHarcamasi.KrediKartiId != OdemeKarti?.Id || kartHarcamasi.Tutar != OdemeTutari))
        { Hata = "Seçilen kart harcaması ödeme kartı ve tutarıyla eşleşmiyor. Kart harcamalarını yeniden getirin."; return; }
        // gap-coklu-giris-cift-sayim-mutabakat-6: taksitli kart alışı tek taksitte girilirse ilk ekstre borcu bütün tutar olurdu.
        var taksitli = TaksitGirilebilir && (OdemeTaksitSayisi != 1 || OdemeIlkKesimVar);
        if (taksitli && OdemeTaksitSayisi is < 1 or > 60)
        { Hata = "Taksit sayısı 1 ile 60 arasında olmalı."; return; }
        if (taksitli && OdemeIlkKesimVar && OdemeIlkKesimTarihi.Date < OdemeTarihi.Date)
        { Hata = "İlk kesim tarihi ödeme tarihinden önce olamaz."; return; }
        // Bağlanan mevcut gider kendi kartıyla gider (sunucu kartın eşleşmesini ister): kart eski/kapalıysa listede yoktur.
        var g = new AlisOdemeYaz(_secili.Surum, Guid.Empty, kartHarcamasi?.Tarih ?? DateOnly.FromDateTime(OdemeTarihi), OdemeTutari,
            MevcutGiderKullan ? SeciliGider!.Veri.KrediKartiId : OdemeKarti?.Id, MevcutGiderKullan ? SeciliGider!.Veri.Id : null, OdemeNotu,
            MevcutKartHarcamaId: kartHarcamasi?.Id,
            TaksitSayisi: taksitli && OdemeTaksitSayisi > 1 ? OdemeTaksitSayisi : null,
            IlkKesimTarihi: taksitli && OdemeIlkKesimVar ? DateOnly.FromDateTime(OdemeIlkKesimTarihi) : null);
        var alisId = _secili.Id;
        // Yanıtı kaybolan ödeme aynı alışa aynı bilgilerle yeniden gönderilirse aynı anahtarla gider.
        g = g with { IstekId = _odemeAnahtari.Al(new { AlisId = alisId, g }) };
        // Mevcut kayda bağlama yeni para çıkışı değildir: benzer kayıt sorulmaz.
        if (g.MevcutIslemId is null && g.MevcutKartHarcamaId is null
            && !await OdemeBenzerlik.DevamEdilebilirAsync(new(BenzerAramaTurleri.AlisOdeme, g.Tarih, g.Tutar, g.KrediKartiId, AlisId: alisId), new { alisId, g }, () => Gecerli(nesil) && _secili?.Id == alisId))
            return;
        try
        {
            if (!SonucuUygula(await _api.AlisOdemeKaydetAsync(_secili.Id, g), nesil))
                return;
            OdemeBenzerlik.Temizle();
            Mesaj = g.MevcutKartHarcamaId is not null ? "Kart harcaması alışa bağlandı; ikinci bir kart harcaması oluşturulmadı."
                : g.TaksitSayisi is { } taksit ? $"Ödeme {taksit} taksitli kart harcaması olarak kaydedildi; her ekstreye taksit tutarı yazılır."
                : g.MevcutIslemId is null ? "Ödeme kaydedildi; tek bir gider oluşturuldu." : "Mevcut gider bağlandı; ikinci bir gider oluşturulmadı.";
        }
        catch (KasaApiException e) when (e.DurumKodu is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
        { if (Gecerli(nesil)) _odemeAnahtari.Temizle(); throw; }
    });

    [RelayCommand] private async Task OdemeyiAyriKaydetAsync() { if (OdemeBenzerlik.Onayla()) await OdemeKaydetAsync(); }

    partial void OnMevcutGiderKullanChanged(bool value)
    {
        OnPropertyChanged(nameof(YeniOdemeGirisi));
        OnPropertyChanged(nameof(KartHarcamasiBaglanabilir));
        OnPropertyChanged(nameof(OdemeAlanlariAcik));
        OnPropertyChanged(nameof(TaksitGirilebilir));
        if (value)
        { KartHarcamalariniTemizle(); GideriOdemeFormunaYansit(); }
        else
        { SeciliGider = null; OdemeTutari = 0; OdemeKarti = OdemeKartlari.FirstOrDefault(); }
    }
    /// <summary>Kart değişince önceki kartın harcamaları geçersizdir.</summary>
    partial void OnOdemeKartiChanged(OdemeKartiSecenegi? value)
    {
        OnPropertyChanged(nameof(KartHarcamasiBaglanabilir));
        OnPropertyChanged(nameof(TaksitGirilebilir));
        if (SeciliKartHarcamasi?.Veri is { } h && h.KrediKartiId == value?.Id)
            return;
        KartHarcamalariniTemizle();
    }
    partial void OnSeciliKartHarcamasiChanged(KartHarcamasiSecenegi? value)
    {
        OnPropertyChanged(nameof(OdemeAlanlariAcik));
        OnPropertyChanged(nameof(TaksitGirilebilir));
        if (value?.Veri is not { } h)
            return;
        OdemeTarihi = h.Tarih.ToDateTime(TimeOnly.MinValue);
        OdemeTutari = h.Tutar;
    }
    private void KartHarcamalariniTemizle() { SeciliKartHarcamasi = null; BaglanabilirKartHarcamalari.Clear(); }

    /// <summary>Seçili takipli kartın alışa bağlanabilecek (gidere bağlı olmayan) harcamaları; tutar girilmişse yalnız o tutar.
    /// Ekstre önce işlenmişse ödeme bu harcamaya bağlanır, ikinci harcama oluşmaz.</summary>
    [RelayCommand]
    private Task KartHarcamalariniGetirAsync() => YurutAsync(async nesil =>
    {
        if (!EditorMu || !KartHarcamasiBaglanabilir || OdemeKarti?.Id is not { } kart)
            return;
        decimal? tutar = ParaAyristirici.GecerliMi(OdemeTutari) && OdemeTutari > 0 && SeciliKartHarcamasi?.Veri is null ? OdemeTutari : null;
        var liste = await _api.BaglanabilirKartHarcamalariAsync(kart, tutar);
        if (!Gecerli(nesil) || OdemeKarti?.Id != kart)
            return;
        Degistir(BaglanabilirKartHarcamalari, liste.Select(h => new KartHarcamasiSecenegi(h)).Prepend(new KartHarcamasiSecenegi(null)));
        SeciliKartHarcamasi = BaglanabilirKartHarcamalari[0];
        Mesaj = liste.Count == 0 ? "Bu kartta bağlanabilecek kart harcaması yok; ödeme yeni kart harcaması olarak kaydedilir." : $"{liste.Count} kart harcaması bulundu; ekstreden gelen harcamayı seçerseniz ikinci harcama oluşmaz.";
    });
    partial void OnSeciliGiderChanged(GiderSecenegi? value) => GideriOdemeFormunaYansit();
    private void GideriOdemeFormunaYansit()
    {
        if (!MevcutGiderKullan || SeciliGider is null)
            return;
        OdemeTarihi = SeciliGider.Veri.Tarih.ToDateTime(TimeOnly.MinValue);
        OdemeTutari = SeciliGider.Veri.TutarTl;
        OdemeKarti = OdemeKartlari.FirstOrDefault(k => k.Id == SeciliGider.Veri.KrediKartiId);
    }
    partial void OnOdemeTutariChanged(decimal value) => OnizlemeyiYenile();
    protected override void RolDegisti()
    {
        DurumuYenile();
        OnPropertyChanged(nameof(DuzeltmeAcik));
    }
    partial void OnTarihChanged(DateTime value) => KirliYap();
    partial void OnTedarikciChanged(string value) => KirliYap();
    partial void OnAlisNotuChanged(string? value) => KirliYap();
    partial void OnKaydedilmemisDegisiklikVarChanged(bool value) => OnizlemeyiYenile();
    /// <summary>Kaydedilmemiş değişiklik ölçütü form açıldığı andaki değerlerdir (tasarım §2): değer geri alınınca uyarı da kalkar.</summary>
    private void KirliYap() { if (!_yansitiliyor) KaydedilmemisDegisiklikVar = _form.Var; }

    private void OnizlemeyiYenile()
    {
        if (_yansitiliyor)
            return;
        OdemeOnizleme.Clear();
        OnizlemeAciklamasi = "Ödeme payları alışın kanal toplamlarına orantılı hesaplanır; kuruş farkları ve önceki ödemeler korunur.";
        if (!ParaAyristirici.GecerliMi(OdemeTutari))
        { OnizlemeAciklamasi = ParaAyristirici.GecersizMesaji; return; }
        if (_secili is null || OdemeTutari <= 0)
            return;
        if (KaydedilmemisDegisiklikVar)
        { OnizlemeAciklamasi = "Ödeme için önce alıştaki değişiklikleri kaydedin."; return; }
        // Kaydedilmiş dağılım esastır; henüz kaydedilmemiş form değişiklikleri ödemeyi etkilemez.
        if (_secili.Kalemler.Any(k => k.Dagilimlar.Sum(d => d.Tutar) != k.Tutar))
        { OnizlemeAciklamasi = "Dağılım eksik. Ödeme kaydedilebilir; kanal dağılımı alış onaylanana kadar bekler."; return; }
        try
        {
            var paylar = _secili.Kalemler.SelectMany(k => k.Dagilimlar).GroupBy(d => d.KanalId)
                .Select(g => new AlisKanalPayi(g.Key, g.Sum(d => d.Tutar))).Where(d => d.Tutar > 0).OrderBy(d => d.KanalId).ToList();
            foreach (var pay in AlisDagitici.Dagit(paylar, _secili.Odenen, OdemeTutari))
                OdemeOnizleme.Add(new(pay.KanalId, Kanallar.FirstOrDefault(k => k.Id == pay.KanalId)?.Ad ?? $"Kanal #{pay.KanalId}", pay.Tutar));
            if (_secili.Durum != AlisDurumlari.Onaylandi)
                OnizlemeAciklamasi = "Kaydedilmiş dağılıma göre tahmin. Alış onaylanana kadar bu ödeme dağılım bekler.";
        }
        catch (ArgumentException) { OnizlemeAciklamasi = "Önizleme için kalan tutarı aşmayan geçerli bir ödeme girin."; }
    }

    private void OdemeFormunuTemizle()
    {
        OdemeBenzerlik.Temizle();
        _odemeAnahtari.Temizle();
        MevcutGiderKullan = false;
        SeciliGider = null;
        OdemeTarihi = DateTime.Today;
        OdemeTutari = 0;
        OdemeNotu = null;
        OdemeKarti = OdemeKartlari.FirstOrDefault();
        OdemeTaksitSayisi = 1;
        OdemeIlkKesimVar = false;
        OdemeIlkKesimTarihi = DateTime.Today;
        KartHarcamalariniTemizle();
    }

    private bool SonucuUygula(AlisDto alis, int nesil)
    {
        if (!Gecerli(nesil))
            return false;
        var eski = Alislar.FirstOrDefault(a => a.Veri.Id == alis.Id);
        if (eski is not null)
            Alislar.Remove(eski);
        Alislar.Insert(0, new(alis));
        SeciliyiGoster(alis);
        GiderSecenekleriniYenile();
        OnPropertyChanged(nameof(DagilimBekleyenTutar));
        OnPropertyChanged(nameof(DagilimBekliyor));
        return true;
    }

    [RelayCommand]
    private Task GiderAraAsync() => YurutAsync(async nesil =>
    {
        if (!EditorMu)
            return;
        var arama = GiderArama.Trim();
        var sayfa = await GiderSayfasiAsync(arama, null);
        if (Gecerli(nesil))
            GiderSayfasiniUygula(sayfa, arama, ekle: false);
    });

    /// <summary>İmleç onu üreten aramaya aittir: arama metni o sayfadan sonra değiştiyse eski imleç yeni süzgeçle birleştirilmez
    /// (daha yeni eşleşmeler atlanır, listeye başka süzgecin kayıtları eklenirdi); arama yeni metinle baştan yapılır.</summary>
    [RelayCommand]
    private Task DahaFazlaGiderAsync() => YurutAsync(async nesil =>
    {
        if (!EditorMu || _giderImleci is null)
            return;
        var arama = GiderArama.Trim();
        var devam = arama == _giderImleciAramasi;
        var sayfa = await GiderSayfasiAsync(arama, devam ? _giderImleci : null);
        if (Gecerli(nesil))
            GiderSayfasiniUygula(sayfa, arama, ekle: devam);
    });

    /// <summary>Arama metni açıklama/notta aranır; metin tutar gibi de okunuyorsa ('2024' bir fatura numarası da olabilir) tutar
    /// okuması eklenir ve metne ya da tutara uyan giderler gelir. Boşsa en yeni giderler.</summary>
    private Task<BaglanabilirGiderSayfasi> GiderSayfasiAsync(string arama, string? imlec)
        => arama.Length == 0 ? _api.BaglanabilirGiderlerAsync(imlec: imlec)
            : _api.BaglanabilirGiderlerAsync(arama, imlec: imlec,
                aramaTutari: ParaAyristirici.Coz(arama, out var tutar, out _) && tutar > 0 ? tutar : null);

    private void GiderSayfasiniUygula(BaglanabilirGiderSayfasi sayfa, string arama, bool ekle)
    {
        var gelen = sayfa.Ogeler.Select(g => new IslemDto(g.Id, g.Tarih, g.Cari, g.TutarTl, g.Kanal, g.Tip, g.Not, g.KrediKartiId, EkstreKayitId: g.EkstreKayitId)).ToList();
        _giderler = ekle ? _giderler.Concat(gelen).DistinctBy(g => g.Id).ToList() : gelen;
        _giderImleci = sayfa.SonrakiImlec;
        _giderImleciAramasi = arama;
        DahaFazlaGiderVar = sayfa.DevamVar && sayfa.SonrakiImlec is not null;
        GiderSecenekleriniYenile();
    }

    private void GiderSecenekleriniYenile()
    {
        var bagli = Alislar.SelectMany(a => a.Veri.Odemeler).Select(o => o.IslemId).ToHashSet();
        // Banka ekstresi gideri bağlanabilir (sunucu listeler; bağlanınca ekstre satırı eşleşmeye döner).
        Degistir(BaglanabilirGiderler, _giderler.Where(i => i.TutarTl > 0 && i.AlisId is null && i.AylikGiderOdemeId is null && i.Tip is GiderTipi.Cari or GiderTipi.KrediKarti && !bagli.Contains(i.Id))
            .OrderByDescending(i => i.Tarih).Select(i => new GiderSecenegi(i)));
    }

    [RelayCommand] private void HesaplariAcKapat() { if (EditorMu) HesaplarAcik = !HesaplarAcik; }
    [RelayCommand] private void YeniAlici() { AliciId = 0; AliciKullanici = ""; AliciAd = ""; AliciSifre = ""; AliciAktif = true; }
    [RelayCommand]
    private void AliciDuzenle(AliciDto alici)
    { if (EditorMu) { AliciId = alici.Id; AliciKullanici = alici.Kullanici; AliciAd = alici.Ad; AliciAktif = alici.Aktif; AliciSifre = ""; } }
    [RelayCommand]
    private Task AliciKaydetAsync() => YurutAsync(async nesil =>
    {
        if (!EditorMu)
            return;
        if (string.IsNullOrWhiteSpace(AliciKullanici) || string.IsNullOrWhiteSpace(AliciAd))
        { Hata = "Alıcının adını ve kullanıcı adını yazın."; return; }
        if ((AliciId == 0 || AliciSifre.Length > 0) && AliciSifre.Length < 8)
        { Hata = "Yeni şifre en az 8 karakter olmalıdır."; return; }
        var g = new AliciYaz(AliciKullanici.Trim(), AliciAd.Trim(), AliciSifre.Length == 0 ? null : AliciSifre, AliciAktif);
        var alici = AliciId == 0 ? await _api.AliciOlusturAsync(g) : await _api.AliciGuncelleAsync(AliciId, g);
        if (!Gecerli(nesil))
            return;
        var eski = Alicilar.FirstOrDefault(a => a.Id == alici.Id);
        if (eski is not null)
            Alicilar.Remove(eski);
        Alicilar.Add(alici);
        YeniAlici();
        Mesaj = "Alıcı hesabı kaydedildi. Pasifleştirme veya şifre değişimi eski oturumu kapatır.";
    });

    /// <summary>Onay penceresinde adı geçen alıcı hesabını siler: hesap pencere açılmadan yakalanır. Alışı olan hesabı sunucu reddeder
    /// (hesap kalır); yeniden deneme aynı istek kimliğini kullanır. Silinen hesap forma yüklüyse form boşalır.</summary>
    public Task AliciSilAsync(AliciDto alici, string gerekce, int onayOturumu) => YurutAsync(async nesil =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Silme nedenini yazın."; return; }
        var g = new AliciSilYaz(Guid.Empty, alici.Kullanici, alici.Aktif, gerekce.Trim());
        g = g with { IstekId = _aliciSilAnahtari.Al(new { alici.Id, g }) };
        await _api.AliciSilAsync(alici.Id, g);
        if (!Gecerli(nesil))
            return;
        _aliciSilAnahtari.Temizle();
        if (Alicilar.FirstOrDefault(a => a.Id == alici.Id) is { } satir)
            Alicilar.Remove(satir);
        if (AliciId == alici.Id)
            YeniAlici();
        Mesaj = "Alıcı hesabı silindi.";
    });

    private void KalemDegisti(object? sender, PropertyChangedEventArgs e) { ToplamlariYenile(); KirliYap(); }
    private void ToplamlariYenile()
    {
        foreach (var ad in new[] { nameof(Toplam), nameof(Dagitilan), nameof(Kalan), nameof(TutarlarGecerli), nameof(DagilimOzeti), nameof(OdemeOzeti), nameof(ToplamMetni) })
            OnPropertyChanged(ad);
    }
    private void DurumuYenile()
    {
        foreach (var ad in new[] { nameof(Secili), nameof(Baslik), nameof(FormBasligi), nameof(KaydetMetni), nameof(Durum), nameof(KaydiAcan), nameof(EditorNotu), nameof(KayitVar), nameof(Duzenlenebilir), nameof(Gonderilebilir), nameof(Onaylanabilir), nameof(IadeEdilebilir), nameof(OdemeAlaniGorunur), nameof(SilmeAlaniGorunur), nameof(Silinebilir), nameof(Odenen) })
            OnPropertyChanged(ad);
        ToplamlariYenile();
        OnizlemeyiYenile();
    }
    private static void Degistir<T>(ObservableCollection<T> hedef, IEnumerable<T> veri)
    { hedef.Clear(); foreach (var satir in veri) hedef.Add(satir); }
}
