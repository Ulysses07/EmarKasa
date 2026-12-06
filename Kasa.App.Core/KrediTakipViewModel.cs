using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core;

public partial class KrediTakipViewModel(IFinansTakipApi api, IKasaApi finans, AuthViewModel auth) : OturumluViewModel(auth), IKaydedilmemisForm
{
    /// <summary>"Yeni kredi" formunun hataları (tasarım 2026-10-02 §1). Sunucu kredi hatalarını alan adı olmadan ({ hata }) döndürür:
    /// sunucu iletisi genel hataya gider.</summary>
    public AlanHatalari Hatalar { get; } = new();
    protected override IEnumerable<AlanHatalari> Formlar => [Hatalar];

    /// <summary>Yeni kredi formunun açıldığı andaki değerleri (tasarım §2); kredi seçiliyken form kapalıdır, değişiklik sayılmaz.</summary>
    private KaydedilmemisDegisiklik? _formIzi;
    private KaydedilmemisDegisiklik FormIzi => _formIzi ??= new(() => new
    {
        Ad,
        CekilenTutar,
        CekimTarihi,
        IlkTaksitTarihi,
        TaksitSayisi,
        AylikOdeme,
        MevcutKredi,
        Kanallar = Kanallar.Where(k => k.Secili).Select(k => k.Veri.Id).ToList(),
    });
    public bool KaydedilmemisDegisiklikVar => Secili is null && FormIzi.Var;
    /// <summary>Yenileme açık formu korur (Ö-4): kabuk sormadan yeniler.</summary>
    public bool YenilemeFormuKorur => true;

    /// <summary>Kabuktan çıkışta "Bırak": yeni kredi formu boşalır.</summary>
    public void DegisiklikleriBirak()
    {
        if (Secili is null)
            YeniForm();
    }

    private readonly TekrarAnahtari _kayit = new(), _taksit = new(), _kapat = new(), _durum = new(), _gecis = new(), _sil = new(), _kapamaGeriAl = new();
    private readonly OnizlemeOnay<KrediGecisYaz, TakipGecisDto> _gecisOnizlemesi = new();
    public ObservableCollection<KrediTakipSatiri> Krediler { get; } = new();
    public ObservableCollection<TaksitSatiri> Taksitler { get; } = new();
    /// <summary>Taksit planı listesinin gösterdiği taksitler (KD-01): işlenmemişler hep, işlenmişler yalnız "İşlenen N taksit" satırı
    /// açıkken. <see cref="Taksitler"/> tam plandır (düzenleme ve sıradaki taksit hesabı onu kullanır).</summary>
    public ObservableCollection<TaksitSatiri> GorunenTaksitler { get; } = new();
    /// <summary>"İşlenen N taksit" satırı açık (işlenmiş taksitler listelenir); kredi açılınca kapanır.</summary>
    [ObservableProperty] private bool _islenenAcik;
    public int IslenenSayisi => Taksitler.Count(t => t.Veri.Durum == TaksitDurumlari.KasayaIslendi);
    public bool IslenenVar => IslenenSayisi > 0;
    public string IslenenBasligi => $"İşlenen {IslenenSayisi} taksit";
    /// <summary>Satırın düğme metni: başlık ve tıklamayla ne olacağı.</summary>
    public string IslenenDugmeMetni => IslenenBasligi + (IslenenAcik ? " · gizle" : " · göster");
    /// <summary>Sıradaki taksit: tarihi en yakın bekleyen (işlenmemiş, iptal olmamış) taksit; yoksa null. Listede vurgulanır.</summary>
    public int? SiradakiTaksitId => Taksitler.Where(t => t.Veri.Durum == TaksitDurumlari.Bekliyor).Select(t => (int?)t.Veri.Id).FirstOrDefault();
    [RelayCommand] private void IslenenleriGoster() => IslenenAcik = !IslenenAcik;
    partial void OnIslenenAcikChanged(bool value) => GorunenTaksitleriYansit();
    /// <summary>Plan (tarih, no sırasıyla) listeye yazılır; katlı liste ve işlenen/sıradaki göstergeleri yenilenir. Açık/kapalı durum
    /// korunur (aynı kredinin güncellenmesi); kredi açılırken <see cref="KrediyiAc"/> önce kapatır.</summary>
    internal void PlanYansit(KrediTakipDto kredi)
    {
        TakipMetni.Doldur(Taksitler, kredi.Taksitler.OrderBy(t => t.Tarih).ThenBy(t => t.No).Select(t => new TaksitSatiri(t)));
        GorunenTaksitleriYansit();
    }
    private void GorunenTaksitleriYansit()
    {
        TakipMetni.Doldur(GorunenTaksitler, Taksitler.Where(t => IslenenAcik || t.Veri.Durum != TaksitDurumlari.KasayaIslendi));
        foreach (var p in new[] { nameof(IslenenSayisi), nameof(IslenenVar), nameof(IslenenBasligi), nameof(IslenenDugmeMetni), nameof(SiradakiTaksitId) })
            OnPropertyChanged(p);
    }
    /// <summary>Ayrıntı kartının başlığı: seçili kredinin adı (KD-02); seçim yokken genel başlık.</summary>
    public string KrediAyrintiBasligi => Secili?.Ad is { Length: > 0 } ad ? ad : "Kredi ayrıntısı";
    public ObservableCollection<TakipKanalSecimi> Kanallar { get; } = new();
    [ObservableProperty] private KrediTakipDto? _secili;
    [ObservableProperty] private string _ad = "";
    [ObservableProperty] private decimal _cekilenTutar;
    [ObservableProperty] private DateTime _cekimTarihi = DateTime.Today;
    [ObservableProperty] private DateTime _ilkTaksitTarihi = DateTime.Today.AddMonths(1);
    [ObservableProperty] private int _taksitSayisi = 12;
    [ObservableProperty] private decimal _aylikOdeme;
    [ObservableProperty] private bool _mevcutKredi;
    [ObservableProperty] private TaksitSatiri? _duzenlenenTaksit;
    [ObservableProperty] private DateTime _taksitTarihi = DateTime.Today;
    [ObservableProperty] private decimal _taksitTutari;
    [ObservableProperty] private string _taksitNotu = "";
    [ObservableProperty] private bool _taksitIptal;
    [ObservableProperty] private string _gerekce = "";
    [ObservableProperty] private DateTime _kapatmaTarihi = DateTime.Today;
    [ObservableProperty] private decimal _kapatmaTutari;
    [ObservableProperty] private bool _kapatmaOnay;
    [ObservableProperty] private DateTime _gecisTarihi = DateTime.Today;
    [ObservableProperty] private string _gecisAciklama = "";
    [ObservableProperty] private string? _gecisOnizleme;
    [ObservableProperty] private bool _gecisOnay;
    /// <summary>Yeni kredi formu yalnız "Kredi ekle" ile açılır (docs/specs/2026-11-26-slop-temizligi.md §8); kredi seçilince kapanır.</summary>
    public bool YeniKredi => Secili is null && YeniFormAcik;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(YeniKredi))] private bool _yeniFormAcik;
    /// <summary>Erken kapama formu yalnız "Erken kapama" ile açılır.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(KapamaGorunur), nameof(KapamaAcilabilir), nameof(KapamaDugmeleriGorunur), nameof(KapamaGeriAlinabilir))] private bool _kapamaAcik;
    public bool KapamaGorunur => YeniTakip && KapamaAcik;
    public bool KapamaAcilabilir => YeniTakip && !KapamaAcik;
    /// <summary>Etkin (iptal edilmemiş) bir "Erken kapama: " taksidi varsa kapama geri alınabilir (docs/specs/2026-12-05-kart-silme-geri-alma.md §4).</summary>
    public bool KapamaGeriAlinabilir => !KapamaAcik && Secili is { YeniTakip: true } k
        && k.Taksitler.Any(t => t.Durum != TaksitDurumlari.Iptal && t.Not?.StartsWith(KrediNotlari.ErkenKapama, StringComparison.Ordinal) == true);
    public bool KapamaDugmeleriGorunur => KapamaAcilabilir || KapamaGeriAlinabilir;
    public bool KrediSecili => Secili is not null;
    public bool YeniTakip => Secili?.YeniTakip == true;
    public bool EskiTakip => Secili is { YeniTakip: false };
    public bool TaksitDuzenlenebilir => DuzenlenenTaksit?.Veri.Durum == TaksitDurumlari.Bekliyor;
    public string KrediOzeti => Secili is { } k ? new KrediTakipSatiri(k).Ozet + "\n" + TakipMetni.Paylar(k.KanalPaylari) : "Yeni kredi bilgilerini girin.";
    public string KapatmaOzeti => !ParaAyristirici.GecerliMi(KapatmaTutari) ? $"{ParaAyristirici.GecersizGosterim}: {ParaAyristirici.BicimHatasi}" : $"{KapatmaTarihi:dd.MM.yyyy} tarihinde {Bicim.Tl(KapatmaTutari)} ₺ kasa çıkışı kaydedilir; yerine geçen ileri taksitler iptal edilir. Bankanın bildirdiği kapama tutarını kullanın.";
    partial void OnSeciliChanged(KrediTakipDto? value)
    {
        KapamaAcik = false;
        foreach (var p in new[] { nameof(YeniKredi), nameof(KrediSecili), nameof(YeniTakip), nameof(EskiTakip), nameof(KrediOzeti), nameof(KrediAyrintiBasligi), nameof(KapamaGorunur), nameof(KapamaAcilabilir),
            nameof(KapamaGeriAlinabilir), nameof(KapamaDugmeleriGorunur) })
            OnPropertyChanged(p);
    }
    /// <summary>Yeni kredi formunun "Vazgeç"i: form temizlenip kapanır (gizli formda kaydedilmemiş değişiklik kalmaz).</summary>
    [RelayCommand]
    private void YeniKapat()
    {
        YeniForm();
        YeniFormAcik = false;
    }
    [RelayCommand] private void KapamaAc() => KapamaAcik = true;
    /// <summary>Erken kapama formunun "Vazgeç"i: tutar ve onay temizlenip form kapanır.</summary>
    [RelayCommand]
    private void KapamaKapat()
    {
        KapatmaTutari = 0;
        KapatmaOnay = false;
        KapamaAcik = false;
    }
    partial void OnDuzenlenenTaksitChanged(TaksitSatiri? value) => OnPropertyChanged(nameof(TaksitDuzenlenebilir));
    partial void OnKapatmaTutariChanged(decimal value) { KapatmaOnay = false; OnPropertyChanged(nameof(KapatmaOzeti)); }
    partial void OnKapatmaTarihiChanged(DateTime value) { KapatmaOnay = false; OnPropertyChanged(nameof(KapatmaOzeti)); }
    /// <summary>Krediler ve kanallar; hata son başarılı listeyi silmez, eski işaretler (tasarım 2026-10-02 §3).</summary>
    public Task YukleAsync()
    {
        SonVeriyiGoster();
        return VeriYukleAsync(async n =>
        {
            var kanallar = await finans.KanallarAsync();
            var krediler = await api.TakipKredilerAsync();
            if (!Gecerli(n))
                return;
            Yansit(kanallar, krediler);
            Tamamlandi("", (kanallar, krediler));
        });
    }

    public override bool SonVeriyiGoster()
        => OnbellektenUygula<(IReadOnlyList<KanalDto>, IReadOnlyList<KrediTakipDto>)>("", v => Yansit(v.Item1, v.Item2));

    private void Yansit(IReadOnlyList<KanalDto> kanallar, IReadOnlyList<KrediTakipDto> krediler)
    {
        // Yenileme açık yeni kredi formunu ezmez: seçili kanallar korunur, form zaten açıksa taban yeniden alınmaz (yazılan kalır).
        var seciliKanallar = Secili is null ? SecilenKanallar() : [];
        TakipMetni.Doldur(Kanallar, kanallar.Select(k => new TakipKanalSecimi(k) { Secili = seciliKanallar.Contains(k.Id) }));
        TakipMetni.Doldur(Krediler, krediler.Select(k => new KrediTakipSatiri(k)));
        if (Secili is { } eski)
        { var mevcut = krediler.FirstOrDefault(k => k.Id == eski.Id); if (mevcut is not null) KrediyiAc(new(mevcut)); else YeniForm(); }
        else if (!FormIzi.Acik)
            FormIzi.Ac();   // yeni kredi formu yüklenen kanal seçimleriyle açıldı
    }
    /// <summary>Kimliği verilen krediyi seçer (bildirim tıklaması: //krediler?KrediId=…); kredi listede yoksa sayfa hatası yazılır.
    /// Alıcı rolü krediye geçemez (KartTakipViewModel.IdIleSec ile aynı kural).</summary>
    public bool IdIleSec(int id)
    {
        if (Auth.AktifRol == Rol.Alici)
            return false;
        var satir = Krediler.FirstOrDefault(k => k.Veri.Id == id);
        if (satir is null)
        {
            Hata = "Kredi bulunamadı. Listeyi yenileyip tekrar deneyin.";
            return false;
        }
        KrediyiAc(satir);
        return true;
    }

    /// <summary>Listeden kredi seçimi: yeni kredi formu yazılmışsa önce onay sorulur (tasarım §2).</summary>
    [RelayCommand]
    private async Task SecAsync(KrediTakipSatiri satir)
    {
        if (Secili is not null || await BirakilabilirAsync(FormIzi))
            KrediyiAc(satir);
    }

    private void KrediyiAc(KrediTakipSatiri satir)
    {
        Hatalar.Temizle();
        Secili = satir.Veri;
        IslenenAcik = false;
        PlanYansit(Secili);
        foreach (var k in Kanallar)
            k.Secili = Secili.KanalPaylari.Any(p => p.KanalId == k.Veri.Id);
        DuzenlenenTaksit = null;
        GecisOnizleme = null;
        GecisOnay = KapatmaOnay = false;
        _gecisOnizlemesi.Temizle();
        Gerekce = "";
    }
    /// <summary>"Yeni kredi / mevcut krediyi ekle": yazılmış yeni kredi formu varsa önce onay sorulur.</summary>
    [RelayCommand]
    private async Task YeniAsync()
    {
        if (Secili is not null || await BirakilabilirAsync(FormIzi))
        {
            YeniForm();
            YeniFormAcik = true;
        }
    }

    /// <summary>Boş yeni kredi formu; formun hataları kalkar.</summary>
    internal void YeniForm()
    {
        Secili = null;
        Ad = "";
        CekilenTutar = AylikOdeme = 0;
        TaksitSayisi = 12;
        MevcutKredi = false;
        CekimTarihi = DateTime.Today;
        IlkTaksitTarihi = DateTime.Today.AddMonths(1);
        Taksitler.Clear();
        IslenenAcik = false;
        GorunenTaksitleriYansit();
        DuzenlenenTaksit = null;
        foreach (var k in Kanallar)
            k.Secili = false;
        GecisOnizleme = null;
        GecisOnay = KapatmaOnay = false;
        _gecisOnizlemesi.Temizle();
        Hatalar.Temizle();
        FormIzi.Ac();
    }
    [RelayCommand] private void TumKanallariSec() { foreach (var k in Kanallar) k.Secili = k.Veri.Aktif; }
    private IReadOnlyList<int> SecilenKanallar() => Kanallar.Where(k => k.Secili).Select(k => k.Veri.Id).ToList();
    private bool Uygula(KrediTakipDto sonuc, int n)
    {
        if (!Gecerli(n))
            return false;
        var eski = Krediler.FirstOrDefault(k => k.Veri.Id == sonuc.Id);
        if (eski is not null)
            Krediler[Krediler.IndexOf(eski)] = new(sonuc);
        else
            Krediler.Add(new(sonuc));
        Secili = sonuc;
        PlanYansit(sonuc);
        Tamamlandi();
        return true;
    }
    /// <summary>Yeni kredi formunun ön doğrulaması (tasarım §1): her kural kendi alanının altında.</summary>
    private bool KrediFormuGecerli(IReadOnlyList<int> kanallar)
    {
        var h = Hatalar;
        h.Denetle(!string.IsNullOrWhiteSpace(Ad), nameof(Ad), "Banka / kredi adı boş olamaz.");
        h.Denetle(ParaAyristirici.GecerliMi(CekilenTutar), nameof(CekilenTutar), ParaAyristirici.GecersizMesaji);
        h.Denetle(CekilenTutar > 0, nameof(CekilenTutar), "Çekilen tutar sıfırdan büyük olmalı.");
        h.Denetle(TaksitSayisi is >= 1 and <= 600, nameof(TaksitSayisi), "Taksit sayısı 1 ile 600 arasında olmalı.");
        h.Denetle(ParaAyristirici.GecerliMi(AylikOdeme), nameof(AylikOdeme), ParaAyristirici.GecersizMesaji);
        h.Denetle(AylikOdeme > 0, nameof(AylikOdeme), "Aylık taksit tutarı sıfırdan büyük olmalı.");
        h.Denetle(kanallar.Count > 0, nameof(Kanallar), "En az bir kanal seçin.");
        return !h.Var;
    }

    [RelayCommand]
    private Task KaydetAsync() => FormIsleAsync(Hatalar, async n =>
    {
        if (!EditorMu || Secili is not null)
            return;
        var kanallar = SecilenKanallar();
        if (!KrediFormuGecerli(kanallar))
            return;
        var g = new KrediTakipYaz(Guid.Empty, Ad.Trim(), CekilenTutar, DateOnly.FromDateTime(CekimTarihi), DateOnly.FromDateTime(IlkTaksitTarihi), TaksitSayisi, AylikOdeme, kanallar, MevcutKredi);
        g = g with { IstekId = _kayit.Al(g) };
        if (Uygula(await api.TakipKrediKaydetAsync(g), n))
        { _kayit.Temizle(); YeniFormAcik = false; Mesaj = g.MevcutKredi ? "Mevcut kredi takibe alındı; ikinci kredi girişi oluşturulmadı." : "Kredi kaydedildi; genel kasa ve seçilen kanal payları aynı hareketi gösterir."; }
    });
    [RelayCommand]
    private void TaksitSec(TaksitSatiri satir)
    {
        DuzenlenenTaksit = satir;
        TaksitTarihi = satir.Veri.Tarih.ToDateTime(TimeOnly.MinValue);
        TaksitTutari = satir.Veri.Tutar;
        TaksitNotu = satir.Veri.Not ?? "";
        TaksitIptal = satir.Veri.Durum == TaksitDurumlari.Iptal;
        Gerekce = "";
    }
    private bool GerekceVar() { if (!string.IsNullOrWhiteSpace(Gerekce)) return true; Hata = "İşlem gerekçesini yazın."; return false; }
    [RelayCommand]
    private Task TaksitKaydetAsync() => YurutAsync(async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: true } kredi || DuzenlenenTaksit is not { } taksit || !GerekceVar())
            return;
        if (!ParaAyristirici.GecerliMi(TaksitTutari))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        if (taksit.Veri.Durum != TaksitDurumlari.Bekliyor && (TaksitTarihi != taksit.Veri.Tarih.ToDateTime(TimeOnly.MinValue) || TaksitTutari != taksit.Veri.Tutar || TaksitIptal != (taksit.Veri.Durum == TaksitDurumlari.Iptal)))
        { Hata = "İşlenmiş taksidin tarih ve tutarı değişmez; yalnız not ekleyebilirsiniz."; return; }
        var g = new KrediTaksitYaz(Guid.Empty, kredi.Surum, DateOnly.FromDateTime(TaksitTarihi), TaksitTutari, TaksitNotu, TaksitIptal, Gerekce.Trim());
        g = g with { IstekId = _taksit.Al(new { kredi.Id, TaksitId = taksit.Veri.Id, g }) };
        if (Uygula(await api.TakipTaksitKaydetAsync(kredi.Id, taksit.Veri.Id, g), n))
        { _taksit.Temizle(); DuzenlenenTaksit = null; Mesaj = "Taksit bilgisi kaydedildi. Not eklemek ikinci kasa çıkışı oluşturmaz."; }
    });
    [RelayCommand]
    private Task KapatAsync() => YurutAsync(async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: true } kredi || !GerekceVar())
            return;
        if (!ParaAyristirici.GecerliMi(KapatmaTutari))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        if (!KapatmaOnay || KapatmaTutari <= 0)
        { Hata = "Bankanın kapama tutarını girin ve kasa etkisini onaylayın."; return; }
        var g = new KrediKapatYaz(Guid.Empty, kredi.Surum, DateOnly.FromDateTime(KapatmaTarihi), KapatmaTutari, Gerekce.Trim());
        g = g with { IstekId = _kapat.Al(new { kredi.Id, g }) };
        if (Uygula(await api.TakipKrediKapatAsync(kredi.Id, g), n))
        { _kapat.Temizle(); KapatmaOnay = false; KapamaAcik = false; Mesaj = "Erken kapama kaydedildi; ileri taksitler geçmişiyle korundu."; }
    });
    /// <summary>Geri alma penceresinin tek pencerelik uyarısı; <paramref name="sayi"/> sunucu önizlemesinden gelir.</summary>
    public static string KapamaGeriAlmaUyarisi(string krediAdi, int sayi)
        => sayi == 0
            ? $"{krediAdi}: Kapama taksiti silinir; geri gelecek iptal edilmiş taksit yok. Geri alma nedenini yazın."
            : $"{krediAdi}: Kapama taksiti silinir ve iptal edilen {sayi} taksit geri gelir. Tarihi geçmiş olanlar kendi günlerinde kasaya işlenir. Geri alma nedenini yazın.";
    /// <summary>Pencere açılmadan önce sunucudan kaç taksidin geri geleceğini sorar; sunucu reddederse (kapama yok) hata yazılır ve
    /// null döner. Sonuç, kredi hâlâ seçiliyse geçerlidir.</summary>
    public async Task<KrediKapamaGeriAlDto?> KapamaGeriAlmaOnizleAsync(KrediTakipDto kredi)
    {
        KrediKapamaGeriAlDto? sonuc = null;
        await YurutAsync(async n =>
        {
            var o = await api.TakipKrediKapamaGeriAlOnizleAsync(kredi.Id);
            if (Gecerli(n) && Secili?.Id == kredi.Id)
                sonuc = o;
        });
        return sonuc;
    }
    /// <summary>Erken kapamayı geri alır: kapama taksiti silinir, iptal edilen taksitler plana döner. <paramref name="kredi"/> pencere
    /// açılmadan yakalanır; pencere açıkken seçim değiştiyse işlem yapılmaz. Yeniden deneme aynı istek kimliğini kullanır.</summary>
    public Task KapamaGeriAlAsync(KrediTakipDto kredi, string gerekce, int onayOturumu) => YurutAsync(async n =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (Secili?.Id != kredi.Id)
        { Hata = "Seçili kredi değişti. Geri almak istediğiniz krediyi yeniden seçip tekrar deneyin."; return; }
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Geri alma nedenini yazın."; return; }
        var g = new KrediKapamaGeriAlYaz(Guid.Empty, kredi.Surum, gerekce.Trim());
        g = g with { IstekId = _kapamaGeriAl.Al(new { kredi.Id, g }) };
        if (Uygula(await api.TakipKrediKapamaGeriAlAsync(kredi.Id, g), n))
        { _kapamaGeriAl.Temizle(); Mesaj = "Erken kapama geri alındı; iptal edilen taksitler plana döndü."; }
    });
    public Task DurumDegistirAsync() => YurutAsync(async n =>
    {
        if (!EditorMu || Secili is null || !GerekceVar())
            return;
        var g = new TakipDurumYaz(Guid.Empty, Secili.Surum, !Secili.Aktif, Gerekce.Trim());
        g = g with { IstekId = _durum.Al(new { Secili.Id, g }) };
        if (Uygula(await api.TakipKrediDurumAsync(Secili.Id, g), n))
        { _durum.Temizle(); Mesaj = "Kredinin arşiv durumu değişti; mali geçmiş korundu."; }
    });
    /// <summary>Onay penceresinde adı geçen krediyi siler (docs/specs/2026-11-30-kredi-silme.md): kredi, taksit planı ve kasaya etkisi
    /// kalkar, gerekçe denetim kaydına yazılır. <paramref name="kredi"/> pencere açılmadan yakalanır; pencere açıkken seçim değiştiyse
    /// (bildirim başka krediyi açtı) silinmez. Sunucu reddederse (kilitli ay, sürüm) kredi kalır; yeniden deneme aynı istek kimliğini kullanır.</summary>
    public Task SilAsync(KrediTakipDto kredi, string gerekce, int onayOturumu) => YurutAsync(async n =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (Secili?.Id != kredi.Id)
        { Hata = "Seçili kredi değişti. Silmek istediğiniz krediyi yeniden seçip tekrar deneyin."; return; }
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Silme nedenini yazın."; return; }
        var g = new KrediSilYaz(Guid.Empty, kredi.Surum, gerekce.Trim());
        g = g with { IstekId = _sil.Al(new { kredi.Id, g }) };
        await api.TakipKrediSilAsync(kredi.Id, g);
        if (!Gecerli(n))
            return;
        _sil.Temizle();
        if (Krediler.FirstOrDefault(k => k.Veri.Id == kredi.Id) is { } satir)
            Krediler.Remove(satir);
        YeniForm();
        Mesaj = "Kredi silindi; kasaya etkisi kalktı.";
    });
    private KrediGecisYaz GecisGovde()
    {
        var g = new KrediGecisYaz(Guid.Empty, Secili!.Surum, DateOnly.FromDateTime(GecisTarihi), SecilenKanallar(), GecisAciklama.Trim(), false);
        return g with { IstekId = _gecis.Al(new { Secili.Id, g }) };
    }
    [RelayCommand]
    private Task GecisOnizleAsync() => YurutAsync(async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: false } kredi)
            return;
        GecisOnay = false;
        GecisOnizleme = null;
        if (!await _gecisOnizlemesi.IsteAsync(GecisGovde, g => api.TakipKrediGecisOnizlemeAsync(kredi.Id, g), () => Gecerli(n) && Secili?.Id == kredi.Id))
            return;
        GecisOnizleme = TakipMetni.Gecis(_gecisOnizlemesi.Onizleme!);
    });
    [RelayCommand]
    private Task GecisiOnaylaAsync() => YurutAsync(async n =>
    {
        if (!EditorMu || Secili is not { YeniTakip: false } kredi)
            return;
        var g = GecisGovde();
        if (!GecisOnay || _gecisOnizlemesi.Onizleme is not { KabulEdilebilir: true } || !_gecisOnizlemesi.Gecerli(g))
        { Hata = "Güncel geçiş önizlemesini inceleyip onay kutusunu işaretleyin."; return; }
        g = g with { Onay = true };
        if (Uygula(await api.TakipKrediGecisAsync(kredi.Id, g), n))
        { _gecis.Temizle(); GecisOnay = false; GecisOnizleme = null; Mesaj = "Yeni kredi takibi açıldı; eski çekim yeniden gelir yazılmadı."; }
    });
    protected override void OturumTemizle()
    {
        Krediler.Clear();
        Kanallar.Clear();
        YeniForm();
        Gerekce = GecisAciklama = TaksitNotu = "";
        KapatmaTutari = TaksitTutari = 0;
        foreach (var key in new[] { _kayit, _taksit, _kapat, _durum, _gecis, _sil, _kapamaGeriAl })
            key.Temizle();
    }
}

public partial class TakipOzetViewModel(IFinansTakipApi api, AuthViewModel auth) : OturumluViewModel(auth)
{
    public ObservableCollection<TakipOlaySatiri> Olaylar { get; } = new();

    /// <summary>Kasalar'da yaklaşan ödemelerin ilk bu kadarı görünür; gerisi "Tümünü göster" ile açılır (UX KS-01).</summary>
    public const int KisaListeSiniri = 5;
    /// <summary>Ekranda gösterilen olaylar: tümü açık değilse ilk <see cref="KisaListeSiniri"/>; <see cref="Olaylar"/> hepsini tutar.</summary>
    public ObservableCollection<TakipOlaySatiri> GorunenOlaylar { get; } = new();
    [ObservableProperty] private bool _tumuAcik;
    /// <summary>Liste sınırı aşıyorsa düğme görünür.</summary>
    public bool KisaListeDugmesiVar => Olaylar.Count > KisaListeSiniri;
    public string KisaListeDugmesiMetni => TumuAcik ? "Daha az göster" : $"Tümünü göster ({Olaylar.Count})";
    [RelayCommand]
    private void KisaListeDegistir()
    {
        TumuAcik = !TumuAcik;
        KisaListeyiYenile();
    }
    private void KisaListeyiYenile()
    {
        var gorunen = TumuAcik ? Olaylar : Olaylar.Take(KisaListeSiniri);
        TakipMetni.Doldur(GorunenOlaylar, gorunen.ToList());
        OnPropertyChanged(nameof(KisaListeDugmesiVar));
        OnPropertyChanged(nameof(KisaListeDugmesiMetni));
    }
    [ObservableProperty] private int _gun = 30;
    [ObservableProperty] private string _ozet = "";
    [ObservableProperty] private IReadOnlyList<TakipKanalPayi>? _kanalKartBorclari;
    [ObservableProperty] private string _belirsizBorcOzeti = "";
    /// <summary>Takip özeti; hata son başarılı özeti ve kanal kart borçlarını silmez, eski işaretler (tasarım 2026-10-02 §3).
    /// <see cref="KanalKartBorclari"/> yalnız başarılı yüklemede değişir.</summary>
    [RelayCommand]
    public Task YukleAsync()
    {
        SonVeriyiGoster();
        return VeriYukleAsync(async n =>
        {
            VeriHazir = false;
            var gun = Gun;
            var v = await api.TakipOzetAsync(gun);
            if (!Gecerli(n))
                return;
            Yansit(v);
            Tamamlandi($"gun={gun}", v);
        });
    }

    public override bool SonVeriyiGoster() => OnbellektenUygula<TakipOzetDto>($"gun={Gun}", Yansit);
    /// <summary>Panelin ana sayfa yanıtındaki takip özetini (bakiyelerle aynı anlık görüntü) istek atmadan yansıtır. Özet
    /// yoksa (eski sunucu) ya da başka gün ufku için alındıysa (panel yüklenirken gün değişti) özet uçtan yüklenir.</summary>
    public Task PaneldenYukleAsync(TakipOzetDto? ozet, int gun)
    {
        if (ozet is null || gun != Gun)
            return YukleAsync();
        BekleyenleriIptalEt();
        Hata = null;
        Mesaj = null;
        Yansit(ozet);
        Tamamlandi($"gun={gun}", ozet);
        return Task.CompletedTask;
    }
    private void Yansit(TakipOzetDto v)
    {
        Ozet = $"Toplam kart borcu {Bicim.Tl(v.KartBorcu)} ₺ · kalan planlı kredi ödemesi {Bicim.Tl(v.KalanKrediPlani)} ₺" + (v.KartAlacakBakiyesi > 0 ? $"\nKart alacak bakiyesi: {Bicim.Tl(v.KartAlacakBakiyesi)} ₺. Diğer kartların borcundan düşülmez." : "");
        KanalKartBorclari = v.KanalKartBorclari;
        BelirsizBorcOzeti = v.KanalKartBorclari is null ? "Kanallara göre kart borcu bilgisi alınamadı." : $"Dağılım bekleyen kart borcu: {Bicim.Tl(v.KanalKartBorclari.Where(p => p.KanalId is null).Sum(p => Math.Max(0, p.Tutar)))} ₺";
        TakipMetni.Doldur(Olaylar, v.Olaylar.Select(o => new TakipOlaySatiri(o, v.Tarih)));
        KisaListeyiYenile();
    }
    protected override void OturumTemizle() { Olaylar.Clear(); TumuAcik = false; KisaListeyiYenile(); Ozet = ""; KanalKartBorclari = null; BelirsizBorcOzeti = ""; }
}
