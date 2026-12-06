using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core;

public partial class IslemlerViewModel : OturumluViewModel, IKaydedilmemisForm
{
    private readonly IKasaApi _api;
    /// <summary>Yeni gider için tekrar anahtarı (appcore-5): istek zaman aşımına uğrayıp sunucuda yine de kaydedildiyse aynı
    /// formun yeniden gönderimi aynı kimliği taşır, sunucu ikinci gider açmaz. Başarıda, yeni formda ve düzenlemeye geçişte sıfırlanır.</summary>
    private readonly TekrarAnahtari _giderAnahtari = new();
    /// <summary>Türünü değiştir isteğinin kayıt başına tekrar anahtarı: yanıtı belirsiz kalan istek aynı gövdeyle yeniden gönderilince sunucu ikinci kez işlemez.</summary>
    private readonly KayitBasinaTekrarAnahtari _turAnahtarlari = new();
    public BenzerKayitKontrolu GiderBenzerlik { get; }
    public IslemlerViewModel(IKasaApi api, AuthViewModel auth, IBenzerKayitApi? benzerlikApi = null, TimeProvider? zaman = null) : base(auth)
    {
        _api = api;
        _zaman = zaman ?? TimeProvider.System;
        GiderBenzerlik = new(benzerlikApi ?? api as IBenzerKayitApi);
        _listeHatti = new(Yurutucu);
        _kaynakHatti = new(Yurutucu);
        _gelenHatti = new(Yurutucu);
        // HD-02: tip seçenekleri sabittir; kaynak yüklemesi başarısız olsa da görünür.
        foreach (var t in new[] { GiderTipi.Cari, GiderTipi.SabitGider, GiderTipi.KrediKarti })
            TipCipleri.Add(new SecimCipi(TipAdi(t)));
        TipVurgu();
        // İŞ-04: formun üstündeki seçim; varsayılan "Gider". Gider formunun hatası gösterilecekse o form açılır.
        FormSecenekleri.Add(new SecimCipi(GiderFormuAdi) { Secili = true });
        FormSecenekleri.Add(new SecimCipi(GelirFormuAdi));
        Hatalar.GosterIstendi += (_, _) => GelirFormuAcik = false;
        _form = new(() => FormGovdesi());
        _form.Ac();
    }

    public const string GiderFormuAdi = "Gider";
    public const string GelirFormuAdi = "Kanal geliri";

    /// <summary>Formun üstündeki iki seçenek: "Gider" ve "Kanal geliri" (hangi formun görüneceği).</summary>
    public ObservableCollection<SecimCipi> FormSecenekleri { get; } = new();
    /// <summary>Kanal geliri formu açık; false ise gider formu. Geçiş formlardaki yazılanları silmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GiderFormuGorunur), nameof(GelirFormuGorunur))]
    private bool _gelirFormuAcik;
    public bool GiderFormuGorunur => !GelirFormuAcik;
    public bool GelirFormuGorunur => GelirFormuAcik;
    partial void OnGelirFormuAcikChanged(bool value)
    {
        foreach (var secenek in FormSecenekleri)
            secenek.Secili = (secenek.Ad == GelirFormuAdi) == value;
    }
    [RelayCommand] private void SecForm(SecimCipi s) => GelirFormuAcik = s.Ad == GelirFormuAdi;

    /// <summary>"Ortak" kanal çipinin fare ve ekran okuyucu ipucu (İŞ-06): ad "Ortak" kalır, anlamı çipte söylenir.</summary>
    public const string OrtakIpucu = "Aktif kanallara bölünür";

    /// <summary>Gider formunun hataları (tasarım 2026-10-02 §1): alan → ileti ve formun genel hatası.</summary>
    public AlanHatalari Hatalar { get; } = new();
    protected override IEnumerable<AlanHatalari> Formlar => [Hatalar];

    /// <summary>Sunucunun gider doğrulama alanları (KayitGirdileri.Islem; küçük harf) → formun alanları.</summary>
    private static readonly Dictionary<string, string> SunucuAlanlari = new()
    {
        ["tarih"] = nameof(DuzenTarih),
        ["cari"] = nameof(DuzenCari),
        ["tutartl"] = nameof(DuzenTutar),
        ["kanal"] = nameof(DuzenKanal),
        ["tip"] = nameof(DuzenTip),
        ["not"] = nameof(DuzenNot),
        ["kredikartiid"] = nameof(DuzenKrediKartiId),
        ["taksitsayisi"] = nameof(DuzenTaksitSayisi),
        ["ilkkesimtarihi"] = nameof(DuzenIlkKesimTarihi),
        ["giderturu"] = nameof(SeciliGiderTuru),
    };

    /// <summary>Gider formunun açıldığı andaki değerleri (yeni ya da düzenlenen kayıt): kaydedilmemiş değişiklik ölçütü.</summary>
    private readonly KaydedilmemisDegisiklik _form;
    public bool KaydedilmemisDegisiklikVar => _form.Var;
    /// <summary>Yenileme formu korumaz (Ö-4): kabuk kirli formda sorar, otomatik yenilemez.</summary>
    public bool YenilemeFormuKorur => false;

    /// <summary>Yazılmış değişiklikleri bırakır: düzenlenen kayıt açıldığı değerlerine, yeni form boşa döner.</summary>
    public void DegisiklikleriBirak()
    {
        if (_duzenlenen is { } kayit)
            Duzenle(kayit);
        else
            FormuSifirla();
    }

    /// <summary>Form başlığı (İŞ-03): yeni kayıtta "Yeni işlem", düzenlemede "Düzenleniyor: 02.08.2026 · Ege Gıda".</summary>
    public string FormBasligi => DuzenId == 0 || _duzenlenen is null ? "Yeni işlem" : $"Düzenleniyor: {_duzenlenen.Tarih:dd.MM.yyyy} · {_duzenlenen.Cari}";
    public string KaydetMetni => DuzenId == 0 ? "Kaydet" : "Değişikliği kaydet";
    /// <summary>Düzenleme modunda "Vazgeç" görünür ve düzenlenen satır listede vurgulanır.</summary>
    public bool DuzenlemeModu => DuzenId != 0;

    /// <summary>Oturum değişince bekleyen kayıt, liste ve gelir yanıtları eskir (sonuçları, hataları ve bitişleri yansımaz; gösterge,
    /// hata ve ileti tabanda kalkar); önceki oturumun formu, listesi ve gelir formu UI bağlamında kalkar.</summary>
    protected override void OturumTemizle()
    {
        GiderBenzerlik.Temizle();
        FormuSifirla();
        GelenTemizle();
        ListeTemizle();
    }

    /// <summary>Kanal filtresi "tüm kanallar" çip/etiket metni (gerçek kanal olamaz).</summary>
    private const string TumKanal = "Tümü";

    public ObservableCollection<IslemDto> Islemler { get; } = new();

    /// <summary>Gider formu kanal çipleri: aktif kanallar + "Ortak".</summary>
    public ObservableCollection<SecimCipi> GiderKanallari { get; } = new();

    /// <summary>Gider tipi çipleri: Diğer gider · Sabit gider · Kredi kartı.</summary>
    public ObservableCollection<SecimCipi> TipCipleri { get; } = new();

    /// <summary>Kart harcaması için kart çipleri (yalnız "Kredi kartı" tipi seçiliyken görünür). K3: yalnız yeni takipteki ve
    /// yeni kullanıma açık kartlar; düzenlenen eski kaydın eski kartı ayrıca "(eski kart)" olarak eklenir.</summary>
    public ObservableCollection<KartCipi> KartCipleri { get; } = new();

    /// <summary>K3 iletisi: sunucunun reddiyle aynı.</summary>
    public const string TakipliKartIletisi = "Kredi kartı gideri için yeni takipteki bir kart seçin. Kart eski takipteyse önce kart ekranından yeni takibe geçirin.";

    private IReadOnlyList<KrediKartiDto> _kartlar = [];
    /// <summary>Düzenlenen mevcut kayıt (yeni kayıtta null): eski kartsız/eski kartlı K.K kaydı kendi kartıyla kalabilir.</summary>
    private IslemDto? _duzenlenen;
    /// <summary>Düzenlenen giderin okunduğu andaki sürümü (contract-6; yeni kayıtta 0): kayıtla gönderilir, gider arada başka oturumda
    /// değiştiyse sunucu 409 verir.</summary>
    private int _duzenSurum;

    /// <summary>Gelen (kanal geliri) formu kanal çipleri: aktif kanallar.</summary>
    public ObservableCollection<SecimCipi> GelenKanallari { get; } = new();

    /// <summary>Liste filtresi kanal çipleri: "Tümü" + aktif kanallar + "Ortak".</summary>
    public ObservableCollection<SecimCipi> FiltreKanallari { get; } = new();

    /// <summary>Liste filtresi hızlı zaman çipleri: Tümü · Bu ay · Geçen ay.</summary>
    public ObservableCollection<SecimCipi> FiltreZamanlar { get; } = new();

    /// <summary>Dönem (hafta) seçici kaynağı — en yeni dönem üstte.</summary>
    public ObservableCollection<DonemDto> FiltreDonemler { get; } = new();

    private readonly List<DonemDto> _donemler = new();

    // Filtre kaynakları (IslemlerAsync'e geçer)
    [ObservableProperty] private string? _filtreKanal;        // null = tüm kanallar
    /// <summary>Liste süzgeci gider türü seçenekleri (tüm türler · türü belirlenmemiş · her tür) ve seçili olanı.</summary>
    public IReadOnlyList<GiderTuruSecenegi> FiltreGiderTurleri => GiderTuruSecimi.FiltreSecenekleri;
    [ObservableProperty] private GiderTuruSecenegi _seciliFiltreGiderTuru = GiderTuruSecimi.FiltreSecenekleri[0];
    /// <summary>IslemlerAsync'e geçen tür süzgeci: "tüm türler" seçiliyse null.</summary>
    private string? FiltreTuruKodu => string.IsNullOrEmpty(SeciliFiltreGiderTuru?.Kod) ? null : SeciliFiltreGiderTuru.Kod;
    [ObservableProperty] private DateOnly? _filtreBaslangic;
    [ObservableProperty] private DateOnly? _filtreBitis;
    [ObservableProperty] private DonemDto? _seciliDonem;      // dönem picker seçimi
    [ObservableProperty] private decimal _filtreToplam;
    [ObservableProperty] private int _filtreSayi;
    [ObservableProperty] private string _filtreOzet = "";
    private string? _filtreZamanKod = TumKanal;               // null = dönem picker aktif
    /// <summary>Seçili haftanın başlangıcı: seçici kaynağı yenilenince aynı hafta geri seçilir.</summary>
    private DateOnly? _seciliDonemBaslangic;
    /// <summary>Seçici kaynağı yenilenirken Picker'ın yazdığı boş seçim ve geri seçim listeleme tetiklemez.</summary>
    private bool _donemlerYenileniyor;

    // Liste durumu: yalnız en son başlatılan liste isteğinin sonucu, hatası ve bitişi ekrana yansır.
    private readonly SonIstekHatti _listeHatti;
    private IstekBileti? _listeBileti;
    private string? _sonrakiImlec;
    // Kaynak (kanal, dönem, kart) durumu: yalnız en son başlatılan tam yüklemenin kaynakları uygulanır. Aradaki süzgeç
    // değişimi yalnız listeyi yeniler, kaynakları eskitmez; oturum değişimi eskitir.
    private readonly SonIstekHatti _kaynakHatti;
    [ObservableProperty] private bool _listeYukleniyor;
    [ObservableProperty] private bool _devamVar;
    [ObservableProperty] private bool _dahaFazlaYukleniyor;
    /// <summary>Liste yükleme hatası (tüm rollere, listenin üstünde); form hataları <see cref="Hatalar"/>'da kalır.</summary>
    [ObservableProperty] private string? _yuklemeHatasi;
    /// <summary>Gösterilen liste güncel süzgecin başarılı yanıtıdır; yüklenirken ve hatada false (boş liste başlığı gizlenir).</summary>
    [ObservableProperty] private bool _veriVar;
    [ObservableProperty] private string _bosListeBasligi = "Henüz işlem yok";
    [ObservableProperty] private string _bosListeAciklamasi = "İlk kayıtla liste burada oluşur.";

    /// <summary>Son başlatılan liste yüklemesi (dönem seçimi gibi beklenmeden başlayan yüklemeler için).</summary>
    public Task ListeYuklemesi { get; private set; } = Task.CompletedTask;

    /// <summary>Kanal, dönem ve kart kaynaklarını getirir; uygulanmaları güncellik denetiminden sonradır.</summary>
    private async Task<(IReadOnlyList<KanalDto> Kanallar, IReadOnlyList<DonemDto> Donemler, IReadOnlyList<KrediKartiDto> Kartlar)> KaynaklariGetirAsync()
        => (await _api.KanallarAsync(), await _api.DonemlerAsync(), await _api.KrediKartlariAsync());

    /// <summary>Kaynakları uygular: çipleri ve hafta seçicisini eşitler (liste ayrı istenir).</summary>
    private void KaynaklariUygula(IReadOnlyList<KanalDto> kanallar, IReadOnlyList<DonemDto> donemler, IReadOnlyList<KrediKartiDto> kartlar)
    {
        _kanallar = kanallar;

        var adlar = kanallar.Where(k => k.Aktif).OrderBy(k => k.Sira).Select(k => k.Ad).ToList();
        GelenKanallari.Clear();
        GiderKanallari.Clear();
        foreach (var ad in adlar)
        { GelenKanallari.Add(new SecimCipi(ad)); GiderKanallari.Add(new SecimCipi(ad)); }
        GiderKanallari.Add(new SecimCipi(KanalEtiketleri.Ortak) { Ipucu = OrtakIpucu });
        SenkronSecim();

        _kartlar = kartlar;
        KartCipleriniKur();
        TipVurgu();

        FiltreKanallari.Clear();
        FiltreKanallari.Add(new SecimCipi(TumKanal));
        foreach (var ad in adlar)
            FiltreKanallari.Add(new SecimCipi(ad));
        FiltreKanallari.Add(new SecimCipi(KanalEtiketleri.Ortak) { Ipucu = OrtakIpucu });

        if (FiltreZamanlar.Count == 0)
        {
            FiltreZamanlar.Add(new SecimCipi(TumKanal));
            FiltreZamanlar.Add(new SecimCipi("Bu ay"));
            FiltreZamanlar.Add(new SecimCipi("Geçen ay"));
        }

        DonemleriEsitle(donemler);

        _donemler.Clear();
        _donemler.AddRange(donemler);

        FiltreVurgu();
    }

    /// <summary>Hafta seçici kaynağını yalnız değiştiyse yeniler ve seçili haftayı başlangıcıyla geri seçer. MAUI Picker
    /// kaynağı sıfırlanınca seçimi düşürüp VM'ye null yazar; bu yazım yok sayılır. Seçili hafta artık listede yoksa
    /// süzgeç görünmez bir aralıkta kalmasın diye "Tümü"ne döner.</summary>
    private void DonemleriEsitle(IReadOnlyList<DonemDto> donemler)
    {
        var yeni = donemler.OrderByDescending(d => d.Start).ToList();
        if (FiltreDonemler.SequenceEqual(yeni))
            return;
        _donemlerYenileniyor = true;
        try
        {
            TakipMetni.Doldur(FiltreDonemler, yeni);
            SeciliDonem = _seciliDonemBaslangic is { } bas ? FiltreDonemler.FirstOrDefault(d => d.Start == bas) : null;
        }
        finally { _donemlerYenileniyor = false; }
        if (_seciliDonemBaslangic is not null && SeciliDonem is null)
        {
            _seciliDonemBaslangic = null;
            _filtreZamanKod = TumKanal;
            FiltreBaslangic = FiltreBitis = null;
        }
    }

    /// <summary>Liste isteğini başlatır; <paramref name="tam"/> ise önce kaynaklar (kanal, dönem, kart) yüklenir.
    /// Her istek numara alır ve yalnız en son başlatılanın sonucu, hatası ve bitişi ekrana yansır: eski süzgecin geç
    /// yanıtı yeni listeyi ve toplamı ezmez, önce biten eski istek yükleme göstergesini indirmez.</summary>
    /// <returns>Kaynaklar yüklendi mi (gelir formu ancak o zaman hazırlanır).</returns>
    private Task<bool> ListeyiYenile(bool tam = false)
    {
        var bilet = _listeHatti.Baslat();
        _listeBileti = bilet;
        DevamVar = false;
        DahaFazlaYukleniyor = false;
        var yukleme = ListeYukleAsync(bilet, tam ? _kaynakHatti.Baslat() : null);
        ListeYuklemesi = yukleme;
        return yukleme;
    }

    /// <param name="kaynakIstek">Tam yüklemenin kaynak isteği bileti; yalnız liste isteniyorsa null.</param>
    private async Task<bool> ListeYukleAsync(IstekBileti istek, IstekBileti? kaynakIstek)
    {
        bool Guncel() => _listeHatti.Guncel(istek);
        // Aynı süzgecin yenilemesinde gösterilen liste yükleme sürerken ve hatada kalır (tasarım 2026-10-02 §3); başka süzgeçte eski
        // süzgecin listesi gösterilmez.
        var ayniSuzgec = _gosterilenSuzgec is not null && _gosterilenSuzgec == SuzgecMetni();
        ListeYukleniyor = true;
        YuklemeHatasi = null;
        if (!ayniSuzgec)
            VeriVar = false;
        var kaynaklar = kaynakIstek is null;
        try
        {
            if (kaynakIstek is { } k)
            {
                var (kanallar, donemler, kartlar) = await KaynaklariGetirAsync();
                // Sonra başlayan tam yükleme ya da oturum değişimi varken eski kaynaklar uygulanmaz: yeni kanal, kart ve
                // dönem listesini (ya da yeni oturumun ekranını) geç yanıt ezmez.
                if (!_kaynakHatti.Guncel(k))
                    return false;
                KaynaklariUygula(kanallar, donemler, kartlar);
                OnbellegeYaz(KaynakAnahtari, (kanallar, donemler, kartlar));
                kaynaklar = true;
                if (!Guncel())
                    return kaynaklar;
            }
            // Süzgeç istek anında yakalanır; yanıt geldiğinde yalnız bu istek hâlâ en sonuncuysa uygulanır.
            var (bas, bit, kanal, tur, suzgec) = (FiltreBaslangic, FiltreBitis, FiltreKanal, FiltreTuruKodu, SuzgecMetni());
            var sayfa = _api is IIslemSayfalamaApi sayfalama
                ? await sayfalama.IslemlerSayfasiAsync(bas, bit, kanal, null, ct: istek.Iptal, giderTuru: tur)
                : new IslemSayfasiDto(await _api.IslemlerAsync(bas, bit, kanal, null, tur), null, false);
            if (!Guncel())
                return kaynaklar;
            _sonrakiImlec = sayfa.SonrakiImlec;
            DevamVar = sayfa.DevamVar;
            ListeyiUygula(sayfa.Kayitlar, suzgec, bas is not null || bit is not null || kanal is not null || tur is not null);
            _gosterilenSuzgec = suzgec;
            VeriVar = true;
            VeriEski = false;
            SorguYuklenmedi = false;
            SonGuncelleme = _zaman.GetLocalNow();
            OnbellegeYaz(ListeAnahtari(bas, bit, kanal, tur), new IslemListesi(sayfa.Kayitlar, suzgec, _sonrakiImlec, DevamVar), SonGuncelleme.Value);
        }
        catch (Exception hata)
        {
            // Aynı süzgecin listesi hatada kalır ve eski işaretlenir; başka süzgecin listesi ve toplamı gösterilmez, "Henüz işlem yok"
            // da görünmez (VeriVar false). Liste ve kaynaklar salt okumadır: zaman aşımında "sunucuda tamamlanmış olabilir" denmez.
            // Bağlantı kopukken bağlantı hatası listenin üstüne yazılmaz (kabuk şeridi söyler). Başka süzgecin hatasında "Son
            // güncelleme … · güncel olmayabilir" de kalmaz: bu süzgeç hiç yüklenmedi ("Henüz yüklenmedi.").
            if (Guncel())
            {
                if (!(Yurutucu.BaglantiHatasi(hata) && BaglantiKopuk))
                    YuklemeHatasi = OkumaHataMesaji(hata);
                if (ayniSuzgec && VeriVar)
                    VeriEski = true;
                else
                { ListeyiBosalt(); VeriVar = false; VeriEski = false; SonGuncelleme = null; }
            }
        }
        finally { if (Guncel()) ListeYukleniyor = false; }
        return kaynaklar;
    }

    /// <summary>İŞ-01: sunucu artandan (eskiden yeniye) döner; sahip her seferinde listenin dibine kaymasın diye istemci
    /// en yeniyi üste sıralar (eşit tarihte en yeni eklenen kayıt son kimliği taşır).</summary>
    private void ListeyiUygula(IReadOnlyList<IslemDto> liste, string suzgec, bool suzgecli)
    {
        TakipMetni.Doldur(Islemler, liste.OrderByDescending(i => i.Tarih).ThenByDescending(i => i.Id));
        ListeOzetiniYaz(suzgec);
        (BosListeBasligi, BosListeAciklamasi) = suzgecli
            ? ("Bu süzgeçte işlem yok", "Süzgeci değiştirin ya da kanal ve tarihte \"Tümü\"nü seçin.")
            : ("Henüz işlem yok", "İlk kayıtla liste burada oluşur.");
    }

    private void ListeOzetiniYaz(string suzgec)
    {
        FiltreSayi = Islemler.Count;
        FiltreToplam = Islemler.Sum(i => i.TutarTl);
        FiltreOzet = DevamVar
            ? $"{suzgec} · {FiltreSayi} işlem gösteriliyor · gösterilen toplam {Bicim.Tl(FiltreToplam)} ₺"
            : $"{suzgec} · {FiltreSayi} işlem · toplam {Bicim.Tl(FiltreToplam)} ₺";
    }

    /// <summary>Sunucunun tarih/kimlik sıralı sonraki sayfasını listenin altına ekler. Filtre veya oturum arada
    /// değişirse geç yanıtın mevcut listeye karışmasına izin verilmez.</summary>
    [RelayCommand]
    private async Task DahaFazlaYukleAsync()
    {
        if (!DevamVar || DahaFazlaYukleniyor || !VeriVar || _sonrakiImlec is not { } imlec
            || _listeBileti is not { } bilet || _api is not IIslemSayfalamaApi sayfalama)
            return;
        var (bas, bit, kanal, tur, suzgec) = (FiltreBaslangic, FiltreBitis, FiltreKanal, FiltreTuruKodu, _gosterilenSuzgec);
        if (suzgec is null)
            return;
        DahaFazlaYukleniyor = true;
        YuklemeHatasi = null;
        bool Guncel() => _listeHatti.Guncel(bilet) && _gosterilenSuzgec == suzgec;
        try
        {
            var sayfa = await sayfalama.IslemlerSayfasiAsync(bas, bit, kanal, null, imlec, ct: bilet.Iptal, giderTuru: tur);
            if (!Guncel())
                return;
            if (sayfa.DevamVar && (sayfa.SonrakiImlec is null || sayfa.SonrakiImlec == imlec))
                throw new InvalidDataException("İşlem listesinin sonraki sayfa imleci ilerlemedi.");
            var bilinenler = Islemler.Select(i => i.Id).ToHashSet();
            foreach (var kayit in sayfa.Kayitlar.OrderByDescending(i => i.Tarih).ThenByDescending(i => i.Id))
                if (bilinenler.Add(kayit.Id))
                    Islemler.Add(kayit);
            _sonrakiImlec = sayfa.SonrakiImlec;
            DevamVar = sayfa.DevamVar;
            ListeOzetiniYaz(suzgec);
            SonGuncelleme = _zaman.GetLocalNow();
            OnbellegeYaz(ListeAnahtari(bas, bit, kanal, tur), new IslemListesi(Islemler.ToArray(), suzgec, _sonrakiImlec, DevamVar), SonGuncelleme.Value);
        }
        catch (Exception hata)
        {
            if (Guncel() && !(Yurutucu.BaglantiHatasi(hata) && BaglantiKopuk))
                YuklemeHatasi = OkumaHataMesaji(hata);
        }
        finally { if (Guncel()) DahaFazlaYukleniyor = false; }
    }

    /// <summary>Son veri önbelleği (H-1): kaynaklar (kanal, dönem, kart; gider ve gelir formunun kanal çipleri) ve süzgecin listesi.</summary>
    private const string KaynakAnahtari = "kaynak";
    private static string ListeAnahtari(DateOnly? bas, DateOnly? bit, string? kanal, string? tur) => $"liste|{bas:yyyy-MM-dd}|{bit:yyyy-MM-dd}|{kanal}" + (tur is null ? "" : $"|{tur}");
    private sealed record IslemListesi(IReadOnlyList<IslemDto> Liste, string Suzgec, string? SonrakiImlec, bool DevamVar);

    /// <summary>Yeniden kurulan sayfa (H-1): son kaynaklar (kanal çipleri kopukken de seçilebilir) ve geçerli süzgecin son listesi
    /// eski (soluk) gösterilir; yükleme ardından denenir.</summary>
    public override bool SonVeriyiGoster()
    {
        if (SonGuncelleme is not null)
            return false;
        if (OnbellektenOku<(IReadOnlyList<KanalDto>, IReadOnlyList<DonemDto>, IReadOnlyList<KrediKartiDto>)>(KaynakAnahtari, out var k))
        {
            KaynaklariUygula(k.Item1, k.Item2, k.Item3);
            GelenFormunuOnbellektenGoster();
        }
        var (bas, bit, kanal, tur) = (FiltreBaslangic, FiltreBitis, FiltreKanal, FiltreTuruKodu);
        return OnbellektenUygula<IslemListesi>(ListeAnahtari(bas, bit, kanal, tur), v =>
        {
            _sonrakiImlec = v.SonrakiImlec;
            DevamVar = v.DevamVar;
            ListeyiUygula(v.Liste, v.Suzgec, bas is not null || bit is not null || kanal is not null || tur is not null);
            _gosterilenSuzgec = v.Suzgec;
            VeriVar = true;
        });
    }

    private void ListeyiBosalt()
    {
        Islemler.Clear();
        FiltreSayi = 0;
        FiltreToplam = 0;
        FiltreOzet = "";
        _gosterilenSuzgec = null;
        _sonrakiImlec = null;
        DevamVar = false;
        DahaFazlaYukleniyor = false;
    }

    /// <summary>Gösterilen listenin süzgeci (başarılı yüklemenin); liste yoksa null.</summary>
    private string? _gosterilenSuzgec;

    /// <summary>Oturum değişince bekleyen liste yanıtları uygulanmaz, önceki oturumun listesi ve iletileri kalkar.</summary>
    private void ListeTemizle()
    {
        _listeHatti.Birak();
        _listeBileti = null;
        _kaynakHatti.Birak();
        ListeyiBosalt();
        ListeYukleniyor = false;
        VeriVar = false;
        YuklemeHatasi = null;
        SonGuncelleme = null;
        Mesaj = null;
    }

    /// <summary>Etkin süzgecin okunur hali; seçici bir an boş görünse de listenin hangi aralığa süzüldüğü okunur.</summary>
    private string SuzgecMetni()
    {
        var aralik = _filtreZamanKod switch
        {
            null => FiltreBaslangic is { } bas && FiltreBitis is { } bit ? Bicim.Aralik(bas, bit) : "Tüm tarihler",
            TumKanal => "Tüm tarihler",
            var kod => kod,
        };
        var metin = FiltreKanal is { } kanal ? $"{kanal} · {aralik}" : aralik;
        return FiltreTuruKodu is null ? metin : $"{metin} · {SeciliFiltreGiderTuru.Ad}";
    }

    /// <summary>Kaydedilen gider etkin süzgeçte (tarih aralığı, kanal ve tür) görünür mü. <paramref name="tur"/> kaydın gönderilen türüdür:
    /// null ise sunucu kayıtlı türü korumuştur (kaynağından gelen tür) ve süzgece uyup uymadığı bilinmez, görünür sayılır.</summary>
    private bool SuzgecteGorunur(DateOnly tarih, string kanal, string? tur)
        => (FiltreBaslangic is not { } bas || tarih >= bas) && (FiltreBitis is not { } bit || tarih <= bit) && (FiltreKanal is null || FiltreKanal == kanal)
        && (FiltreTuruKodu is not { } suzgec || tur is null || (suzgec == GiderTurleri.BelirlenmemisSuzgeci ? tur.Length == 0 : tur == suzgec));

    /// <summary>Editör form çiplerindeki "seçili" işaretini geçerli kanal değerleriyle eşitler.</summary>
    private void SenkronSecim()
    {
        foreach (var k in GiderKanallari)
            k.Secili = k.Ad == DuzenKanal;
        foreach (var k in GelenKanallari)
            k.Secili = k.Ad == GelenKanal;
    }

    /// <summary>Filtre çiplerinin "seçili" işaretini geçerli filtre durumuyla eşitler.</summary>
    private void FiltreVurgu()
    {
        foreach (var k in FiltreKanallari)
            k.Secili = (k.Ad == TumKanal && FiltreKanal is null) || k.Ad == FiltreKanal;
        foreach (var z in FiltreZamanlar)
            z.Secili = z.Ad == _filtreZamanKod;
    }

    private Task YenidenListele() => ListeyiYenile();

    // ---- Filtre komutları ----
    [RelayCommand]
    private Task SecFiltreKanalAsync(SecimCipi s)
    {
        FiltreKanal = s.Ad == TumKanal ? null : s.Ad;   // OnFiltreKanalChanged vurguyu günceller
        return YenidenListele();
    }

    [RelayCommand]
    private Task SecFiltreGiderTuruAsync(GiderTuruSecenegi s)
    {
        SeciliFiltreGiderTuru = s;
        return YenidenListele();
    }

    [RelayCommand]
    private Task SecFiltreZamanAsync(SecimCipi s)
    {
        _filtreZamanKod = s.Ad;
        _seciliDonemBaslangic = null;
        SeciliDonem = null;                              // dönem picker'ı temizle (OnChanged erken döner)
        (FiltreBaslangic, FiltreBitis) = ZamanAralik(s.Ad);
        FiltreVurgu();
        return YenidenListele();
    }

    partial void OnFiltreKanalChanged(string? value) => FiltreVurgu();

    partial void OnSeciliDonemChanged(DonemDto? value)
    {
        if (_donemlerYenileniyor)
        {
            // Seçici kaynağı yenilenirken: Picker'ın yazdığı boş seçim yok sayılır, geri seçilen haftanın güncel aralığı
            // alınır. Liste, yenilemeyi yapan tam yüklemenin sonunda zaten istenir.
            if (value is not null)
                (FiltreBaslangic, FiltreBitis) = (value.Start, value.End);
            return;
        }
        if (value is null)
            return;                       // temizleme; zaman çipi zaten güncellendi
        _seciliDonemBaslangic = value.Start;
        _filtreZamanKod = null;
        FiltreBaslangic = value.Start;
        FiltreBitis = value.End;
        FiltreVurgu();
        _ = YenidenListele();
    }

    /// <summary>Hızlı zaman çipi kodunu [baslangic, bitis] aralığına çevirir.</summary>
    private (DateOnly?, DateOnly?) ZamanAralik(string kod)
    {
        var bugun = Bugun;
        if (kod == "Bu ay")
            return (new DateOnly(bugun.Year, bugun.Month, 1),
                    new DateOnly(bugun.Year, bugun.Month, DateTime.DaysInMonth(bugun.Year, bugun.Month)));
        if (kod == "Geçen ay")
        {
            var g = bugun.AddMonths(-1);
            return (new DateOnly(g.Year, g.Month, 1),
                    new DateOnly(g.Year, g.Month, DateTime.DaysInMonth(g.Year, g.Month)));
        }
        return (null, null); // Tümü
    }

    /// <summary>Ekrana gelişte ve "Yenile / tekrar dene"de tam yükleme. Hata listenin üstündeki durum şeridinde
    /// (<see cref="YuklemeHatasi"/>) görünür; form hatası alanı temizlenir.</summary>
    public async Task YukleAsync()
    {
        Hata = null;
        Mesaj = null;
        SonVeriyiGoster();
        if (!await ListeyiYenile(tam: true))
            return;
        if (EditorMu)
            await GelenFormunuHazirlaAsync();
    }

    [RelayCommand] private Task YenileAsync() => YukleAsync();

    // İşlem düzenleme
    [ObservableProperty] private int _duzenId;          // 0 = yeni
    [ObservableProperty] private DateTime _duzenTarih = DateTime.Today;
    [ObservableProperty] private string _duzenCari = "";
    [ObservableProperty] private decimal _duzenTutar;
    [ObservableProperty] private string _duzenKanal = "";
    [ObservableProperty] private GiderTipi _duzenTip = GiderTipi.Cari;
    [ObservableProperty] private string? _duzenNot;
    [ObservableProperty] private int? _duzenKrediKartiId;   // dolu = kart harcaması
    /// <summary>Yeni kart giderinin taksit sayısı (1–60) ve isteğe bağlı ilk kesimi (gap-coklu-giris-cift-sayim-mutabakat-6).</summary>
    [ObservableProperty] private int _duzenTaksitSayisi = 1;
    [ObservableProperty] private bool _duzenIlkKesimVar;
    [ObservableProperty] private DateTime _duzenIlkKesimTarihi = DateTime.Today;
    /// <summary>Formdaki gider türü seçenekleri ("Türü belirlenmemiş" ilk, sonra seçilebilir türler).</summary>
    public IReadOnlyList<GiderTuruSecenegi> GiderTuruSecenekleri => GiderTuruSecimi.Secenekler;
    /// <summary>Formda seçili tür; yeni kayıtta "Türü belirlenmemiş". Yazmada her zaman açıkça gönderilir (boş seçim boş dize): alan hiç gönderilmeseydi
    /// sunucu kayıtlı türü korur ya da yeni kayda kaynağın varsayılanını yazar, kullanıcının görmediği bir tür kaydedilirdi.</summary>
    [ObservableProperty] private GiderTuruSecenegi _seciliGiderTuru = GiderTuruSecimi.Belirlenmemis;
    /// <summary>Düzenlenen kaydın türü kaynağından geldi (kart ödemesi, kredi taksidi, çek ödemesi): seçilebilir listede yoktur, formda salt okunur
    /// görünür ve gönderilmez (sunucu kayıtlı türü korur). Türünü değiştir eylemi bu kayıtta da çalışır.</summary>
    public bool GiderTuruSaltOkunur => _duzenlenen?.GiderTuru is { Length: > 0 } tur && !GiderTuruSecimi.SecilebilirMi(tur);

    /// <summary>Kart seçici yalnız "Kredi kartı" tipi seçiliyken görünür.</summary>
    public bool KartSeciciGorunur => DuzenTip == GiderTipi.KrediKarti;
    /// <summary>Taksit yalnız yeni takipli kart giderinde girilir; düzenlemede plan değişmez (ödenmemişse gider silinip yeniden girilir).</summary>
    public bool TaksitGirilebilir => DuzenId == 0 && DuzenTip == GiderTipi.KrediKarti && DuzenKrediKartiId is not null;
    partial void OnDuzenIdChanged(int value)
    {
        foreach (var ad in new[] { nameof(TaksitGirilebilir), nameof(FormBasligi), nameof(KaydetMetni), nameof(DuzenlemeModu) })
            OnPropertyChanged(ad);
    }

    /// <summary>Formun gönderilecek gövdesi; taksit alanları yalnız taksit girilebilirken ve tek taksitten farklıysa doludur.</summary>
    private IslemYaz FormGovdesi()
    {
        var taksitli = TaksitGirilebilir && (DuzenTaksitSayisi != 1 || DuzenIlkKesimVar);
        return new IslemYaz(DateOnly.FromDateTime(DuzenTarih), DuzenCari, DuzenTutar, DuzenKanal, DuzenTip, DuzenNot, DuzenKrediKartiId,
            TaksitSayisi: taksitli && DuzenTaksitSayisi > 1 ? DuzenTaksitSayisi : null,
            IlkKesimTarihi: taksitli && DuzenIlkKesimVar ? DateOnly.FromDateTime(DuzenIlkKesimTarihi) : null, Surum: _duzenSurum,
            GiderTuru: GiderTuruSaltOkunur ? null : SeciliGiderTuru?.Kod ?? "");
    }

    /// <summary>K3: kredi kartı seçiliyken seçilebilecek takipli kart yoksa yol gösterir.</summary>
    public string? KartUyarisi => KartSeciciGorunur && KartCipleri.Count == 0
        ? "Takipte kart yok. Kredi Kartları bölümünden kart ekleyin ya da eski kartı yeni takibe geçirin." : null;

    /// <summary>Çipler: yeni takipteki açık kartlar; düzenlenen eski K.K kaydının eski kartı (listede yoksa) sonda.</summary>
    private void KartCipleriniKur()
    {
        KartCipleri.Clear();
        foreach (var k in _kartlar.Where(k => k.YeniTakip && k.Aktif))
            KartCipleri.Add(new KartCipi(k.Id, k.Ad));
        if (_duzenlenen is { Tip: GiderTipi.KrediKarti, KrediKartiId: { } eski } && KartCipleri.All(k => k.Id != eski))
            KartCipleri.Add(new KartCipi(eski, (_kartlar.FirstOrDefault(k => k.Id == eski)?.Ad ?? "Kart") + " (eski kart)"));
        KartVurgu();
        OnPropertyChanged(nameof(KartUyarisi));
    }

    /// <summary>K3: yeni kredi kartı gideri kartsız kaydedilmez (seçenekler yalnız takipteki kartlardır; sunucu da doğrular).
    /// Mevcut kartsız eski K.K kaydının tutar/not/tarih düzeltmesi serbesttir.</summary>
    private bool KartsizEskiKayit => DuzenId != 0 && _duzenlenen is { Tip: GiderTipi.KrediKarti, KrediKartiId: null } d && d.Id == DuzenId;

    /// <summary>Gider tipi → çip etiketi.</summary>
    private static string TipAdi(GiderTipi t) => t switch
    {
        GiderTipi.SabitGider => "Sabit gider",
        GiderTipi.KrediKarti => "Kredi kartı",
        _ => "Diğer gider",
    };

    /// <summary>Çip etiketi → gider tipi.</summary>
    private static GiderTipi TipDegeri(string ad) => ad switch
    {
        "Sabit gider" => GiderTipi.SabitGider,
        "Kredi kartı" => GiderTipi.KrediKarti,
        _ => GiderTipi.Cari,
    };

    // Çip seçimleri kanal değerini ayarlar; işaretleme OnXChanged içinde eşitlenir.
    [RelayCommand] private void SecGiderKanal(SecimCipi s) => DuzenKanal = s.Ad;
    [RelayCommand] private void SecGelenKanal(SecimCipi s) => GelenKanal = s.Ad;
    [RelayCommand] private void SecTip(SecimCipi s) => DuzenTip = TipDegeri(s.Ad);
    [RelayCommand] private void SecKart(KartCipi s) => DuzenKrediKartiId = s.Id;

    partial void OnDuzenKanalChanged(string value)
    {
        foreach (var k in GiderKanallari)
            k.Secili = k.Ad == value;
    }

    partial void OnDuzenTipChanged(GiderTipi value)
    {
        TipVurgu();
        OnPropertyChanged(nameof(KartSeciciGorunur));
        OnPropertyChanged(nameof(KartUyarisi));
        OnPropertyChanged(nameof(TaksitGirilebilir));
        if (value != GiderTipi.KrediKarti)
            DuzenKrediKartiId = null;
    }

    partial void OnDuzenKrediKartiIdChanged(int? value) { KartVurgu(); OnPropertyChanged(nameof(TaksitGirilebilir)); }

    private void TipVurgu()
    {
        var ad = TipAdi(DuzenTip);
        foreach (var t in TipCipleri)
            t.Secili = t.Ad == ad;
    }

    private void KartVurgu()
    {
        foreach (var k in KartCipleri)
            k.Secili = k.Id == DuzenKrediKartiId;
    }

    /// <summary>"Yeni": sürerken başka kayıt açılmasın, yazılmış değişiklik varsa önce onay sorulur (tasarım §2).</summary>
    [RelayCommand]
    private async Task YeniAsync()
    {
        if (Mesgul)
            return;
        GelirFormuAcik = false;
        if (await BirakilabilirAsync(_form))
            FormuSifirla();
    }

    /// <summary>"Vazgeç" (düzenleme modu): bilerek bırakmaktır, onay sorulmaz; form boş yeni kayda döner.</summary>
    [RelayCommand]
    private void Vazgec() => FormuSifirla();

    /// <summary>Listedeki "Düzenle": sürerken başka kayıt açılmasın. Bağlı kayıt (ekstre, aylık gider, alış) onaydan önce
    /// denetlenir: gereksiz onay sorulmadan genel hataya yazılıp gösterilir. Sonra yazılmış değişiklik varsa onay sorulur.</summary>
    [RelayCommand]
    private async Task DuzenlemeyeGecAsync(IslemDto i)
    {
        if (Mesgul)
            return;
        if (BagliKayitNedeni(i) is { } neden)
        {
            Hatalar.Temizle();
            Hatalar.Genel = neden;
            Hatalar.GosterIste();
            return;
        }
        if (await BirakilabilirAsync(_form))
            Duzenle(i);
    }

    /// <summary>Başka bölüme bağlı kaydın açılmama nedeni (ekstre, aylık gider ya da alış); bağlı değilse null.</summary>
    private static string? BagliKayitNedeni(IslemDto i) => i switch
    {
        { EkstreKayitId: not null } => "Bu kayıt PDF ekstresinden aktarıldı. Ekstre İçe Aktar bölümünden iptal edip doğru bilgilerle yeniden kaydedin.",
        { AylikGiderOdemeId: not null } => "Bu ödeme Aylık Giderler bölümüne bağlı. Düzeltmek için o bölümde iptal edip yeniden ödeme kaydedin.",
        { AlisId: not null } => "Bu gider bir alışa bağlı. Dağılımı Alışlar ekranında iade / düzenle / onayla adımlarıyla değiştirin.",
        _ => null,
    };

    /// <summary>Formu boş yeni kayda döndürür; formun hataları kalkar.</summary>
    private void FormuSifirla()
    {
        GelirFormuAcik = false;
        GiderBenzerlik.Temizle();
        _giderAnahtari.Temizle();
        DuzenId = 0;
        DuzenTarih = DateTime.Today;
        DuzenCari = "";
        DuzenTutar = 0;
        DuzenKanal = "";
        DuzenTip = GiderTipi.Cari;
        DuzenNot = null;
        DuzenKrediKartiId = null;
        DuzenTaksitSayisi = 1;
        DuzenIlkKesimVar = false;
        DuzenIlkKesimTarihi = DateTime.Today;
        _duzenlenen = null;
        _duzenSurum = 0;
        SeciliGiderTuru = GiderTuruSecimi.Belirlenmemis;
        OnPropertyChanged(nameof(GiderTuruSaltOkunur));
        KartCipleriniKur();
        OnPropertyChanged(nameof(FormBasligi));
        Hatalar.Temizle();
        _form.Ac();
    }

    /// <summary>Kaydı forma açar (onay sormaz; listedeki düğme <see cref="DuzenlemeyeGecCommand"/> ile önce sorar). Başka bölüme bağlı
    /// kayıt açılmaz, nedeni formun genel hatasına yazılır.</summary>
    public void Duzenle(IslemDto i)
    {
        Hatalar.Temizle();
        if (BagliKayitNedeni(i) is { } neden)
        { Hatalar.Genel = neden; Hatalar.GosterIste(); return; }
        GelirFormuAcik = false;
        GiderBenzerlik.Temizle();
        _giderAnahtari.Temizle();
        _duzenlenen = i;
        _duzenSurum = i.Surum;
        DuzenId = i.Id;
        DuzenTarih = i.Tarih.ToDateTime(TimeOnly.MinValue);
        DuzenCari = i.Cari;
        DuzenTutar = i.TutarTl;
        DuzenKanal = i.Kanal;
        DuzenTip = i.Tip;
        DuzenNot = i.Not;
        DuzenKrediKartiId = i.KrediKartiId;
        SeciliGiderTuru = GiderTuruSecimi.Bul(i.GiderTuru);
        OnPropertyChanged(nameof(GiderTuruSaltOkunur));
        KartCipleriniKur();
        OnPropertyChanged(nameof(FormBasligi));
        Hatalar.Temizle();
        _form.Ac();
    }

    /// <summary>Ön doğrulama (tasarım §1): en sık hatalar istek gönderilmeden alanın altında söylenir; sunucu kuralı yine denetler.</summary>
    private bool FormGecerli()
    {
        var h = Hatalar;
        h.Denetle(!string.IsNullOrWhiteSpace(DuzenCari), nameof(DuzenCari), "Açıklama boş olamaz.");
        h.Denetle(ParaAyristirici.GecerliMi(DuzenTutar), nameof(DuzenTutar), ParaAyristirici.GecersizMesaji);
        h.Denetle(DuzenTutar != 0, nameof(DuzenTutar), "Tutar sıfır olamaz.");
        h.Denetle(!string.IsNullOrWhiteSpace(DuzenKanal), nameof(DuzenKanal), "Kanal seçin.");
        h.Denetle(DuzenTip != GiderTipi.KrediKarti || DuzenKrediKartiId is not null || KartsizEskiKayit, nameof(DuzenKrediKartiId), TakipliKartIletisi);
        h.Denetle(!TaksitGirilebilir || DuzenTaksitSayisi is >= 1 and <= 60, nameof(DuzenTaksitSayisi), "Taksit sayısı 1 ile 60 arasında olmalı.");
        h.Denetle(!TaksitGirilebilir || !DuzenIlkKesimVar || DuzenIlkKesimTarihi.Date >= DuzenTarih.Date, nameof(DuzenIlkKesimTarihi),
            "İlk kesim tarihi harcamadan önce olamaz.");
        return !h.Var;
    }

    [RelayCommand]
    private Task KaydetAsync() => FormIsleAsync(Hatalar, async n =>
    {
        if (!EditorMu || !FormGecerli())
            return;
        var g = FormGovdesi();
        var id = DuzenId;
        if (id == 0 && !await GiderBenzerlik.DevamEdilebilirAsync(new(BenzerAramaTurleri.Gider, g.Tarih, g.TutarTl, g.KrediKartiId, g.Kanal), g,
            () => Gecerli(n) && DuzenId == id && TakipMetni.Ayni(g, FormGovdesi())))
            return;
        try
        {
            if (DuzenId == 0)
                await _api.IslemOlusturAsync(g with { IstekId = _giderAnahtari.Al(g) });
            else
                await _api.IslemGuncelleAsync(DuzenId, g);
        }
        // contract-6: düzenlenen gider arada başka oturumda değiştiyse (409) ileti gösterilir ve liste güncel kayıtlarla yenilenir;
        // form korunur, gider listeden yeniden açılınca güncel sürümüyle kaydedilir.
        catch (KasaApiException e) when (e.DurumKodu == HttpStatusCode.Conflict && id != 0)
        {
            if (Gecerli(n))
                await ListeyiYenile(tam: true);
            throw;
        }
        if (!Gecerli(n))
            return;
        // Liste yenilenemese de kayıt alınmıştır: başarı ayrı söylenir (liste hatası durum şeridinde), form temizlenir.
        Mesaj = (id == 0 ? "Gider kaydedildi" : "Gider güncellendi")
            + (SuzgecteGorunur(g.Tarih, g.Kanal, g.GiderTuru) ? "." : $"; seçili süzgeç ({SuzgecMetni()}) dışında kaldığı için listede görünmüyor.");
        FormuSifirla();
        await ListeyiYenile(tam: true);
    }, SunucuAlanlari);

    [RelayCommand] private async Task GideriAyriKaydetAsync() { if (GiderBenzerlik.Onayla()) await KaydetAsync(); }

    /// <summary>Listedeki satırın görünen gider türü adı ("Türü belirlenmemiş" dahil).</summary>
    public static string GiderTuruAdi(IslemDto i) => GiderTuruSecimi.Ad(i.GiderTuru);

    /// <summary>Listedeki "Türünü değiştir": yalnız türü yazar (tutar, kanal ve tarih değişmez), bu yüzden ekstreden, alıştan, aylık giderden ya da
    /// krediden gelen ve tam düzenlemesi kapalı kayıtta da çalışır. Başarıda liste yenilenir; kayıt arada başka yerde değiştiyse (409) ileti
    /// gösterilir ve liste güncel kayıtlarla yenilenir.</summary>
    [RelayCommand]
    private Task GiderTuruDegistirAsync(GiderTuruDegisimi d) => YurutAsync(async n =>
    {
        if (!EditorMu)
            return;
        var yaz = new GiderTuruYaz(d.Secenek.Kod, d.Satir.Surum);
        try
        { await _api.GiderTuruDegistirAsync(d.Satir.Id, yaz with { IstekId = _turAnahtarlari.Al(d.Satir.Id, yaz) }); }
        catch (KasaApiException e) when (e.DurumKodu == HttpStatusCode.Conflict)
        {
            if (Gecerli(n))
                await ListeyiYenile(tam: true);
            throw;
        }
        if (!Gecerli(n))
            return;
        Mesaj = "Gider türü değiştirildi.";
        await ListeyiYenile();
    });

    /// <summary>Onay diyaloğundan sonra gelir: kayıt ya da gelir kaydı sürerken silme yapılmaz ve bu söylenir (sessizce yok sayılmaz).</summary>
    [RelayCommand]
    private Task SilAsync(IslemDto i) => YurutAsync(async n =>
    {
        if (i.EkstreKayitId is not null)
        { Hata = "Ekstre kaydı buradan silinemez. Ekstre İçe Aktar bölümünden gerekçeyle iptal edin."; return; }
        if (i.AylikGiderOdemeId is not null)
        { Hata = "Aylık gider ödemesi buradan silinemez. Aylık Giderler bölümünden gerekçeyle iptal edin."; return; }
        if (i.AlisId is not null)
        { Hata = "Bu gider bir alış ödemesine bağlı; bu ekrandan silinemez. Alışlar ekranından kaydı inceleyin."; return; }
        await _api.IslemSilAsync(i.Id, i.Surum);
        if (!Gecerli(n))
            return;
        Mesaj = "Kayıt silindi.";
        await ListeyiYenile(tam: true);
    }, mesgulkenBildir: true);
}

/// <summary>Seçilebilir çip: ad + seçili durumu (çip görünümü buna göre değişir).</summary>
public partial class SecimCipi : ObservableObject
{
    public string Ad { get; }
    public SecimCipi(string ad) => Ad = ad;
    /// <summary>Çipin fare ipucu ve ekran okuyucu ipucu (boşsa yok): CipGrubu yalnız dolu olan çiplere ekler.</summary>
    public string Ipucu { get; init; } = "";
    [ObservableProperty] private bool _secili;
}
