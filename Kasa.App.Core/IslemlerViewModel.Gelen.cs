using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;

namespace Kasa.App.Core;

/// <summary>Gelen (kanal geliri) formu — web app.js incomeDialog aynası. PUT /api/gelenler dönem+kanal toplamını
/// yerine koyar, üstüne eklemez; bu yüzden form tarih değil kasa dönemi seçtirir, dönemin kayıtlı toplamını yükleyip
/// alana doldurur ve kayıt yeni dönem toplamı olarak gider.</summary>
public partial class IslemlerViewModel
{
    private readonly TimeProvider _zaman;
    private IReadOnlyList<KanalDto> _kanallar = Array.Empty<KanalDto>();
    private IReadOnlyList<GelenDto> _gelenler = Array.Empty<GelenDto>();
    private readonly SonIstekHatti _gelenHatti;   // son dönem yüklemesi kazanır
    private bool _gelenDonemAtaniyor;    // VM'nin kendi dönem ataması yükleme tetiklemez
    private bool _gelenSifirOnayi;       // kayıtlı toplamı 0'a indirmek ikinci basışta gider
    private readonly TekrarAnahtari _gelenSil = new();

    /// <summary>Gelir formu dönem seçici kaynağı (yeniden eskiye). Filtre seçicisinden ayrıdır: filtre listesi
    /// yenilenirken Picker seçimi boşaltır, gelir formunun dönemi bundan etkilenmemeli.</summary>
    public ObservableCollection<DonemDto> GelenDonemler { get; } = new();

    [ObservableProperty] private DonemDto? _gelenDonem;
    [ObservableProperty] private string _gelenKanal = "";
    [ObservableProperty] private decimal _gelenTutar;
    /// <summary>Dönem gelirinin içindeki web POS ile gelen kısım (boş = 0); ekstredeki web POS komisyonu kanallara bu orana göre bölünür.</summary>
    [ObservableProperty] private decimal _gelenWebPos;
    [ObservableProperty] private bool _gelenYukleniyor;
    [ObservableProperty] private bool _gelenYuklemeHatasi;
    [ObservableProperty] private string? _gelenBilgi;

    /// <summary>Son başlatılan dönem geliri yüklemesi (eski dönemin geç yanıtı uygulanmaz).</summary>
    public Task GelenYuklemesi { get; private set; } = Task.CompletedTask;

    private DateOnly Bugun => DateOnly.FromDateTime(_zaman.GetLocalNow().DateTime);
    private GelirSecimSonucu GelenSecim => GelirSecimi.Hesapla(_gelenler, _kanallar.FirstOrDefault(k => k.Ad == GelenKanal));

    /// <summary>Seçili dönem ve kanalın kayıtlı toplamı; kayıt yoksa null.</summary>
    public decimal? GelenMevcutToplam => GelenSecim is { Sayi: > 0 } s ? s.Toplam : null;
    public bool GelenSaltOkunur => GelenSecim.SaltOkunur;
    public bool GelenKaydedilebilir => GelenDonem is not null && GelenKanal.Length > 0 && !GelenYukleniyor && !GelenYuklemeHatasi && !GelenSaltOkunur;

    /// <summary>Silinecek dönem gelir satırları (docs/specs/2026-11-30-kanal-geliri-silme.md): editörde, yüklenmiş, seçili dönem ve
    /// kanalın tek normal satırı ya da eski yinelenen grubun bütün satırları (grup düzenlenemez, yalnız bütün olarak silinir); satır
    /// yoksa null.</summary>
    public IReadOnlyList<GelenDto>? GelenSilinecekler => EditorMu && GelenDonem is not null && GelenKanal.Length > 0 && !GelenYukleniyor
        && !GelenYuklemeHatasi && GelirSecimi.Satirlar(_gelenler, _kanallar.FirstOrDefault(k => k.Ad == GelenKanal)) is { Count: > 0 } satirlar
        && (satirlar is [{ EskiYinelenenGrup: false }] || satirlar.All(s => s.EskiYinelenenGrup)) ? satirlar : null;
    public bool GelenSilinebilir => GelenSilinecekler is not null;

    /// <summary>Dönem listesini eşitler, seçili dönemi korur (yoksa bugünün dönemi) ve gelirlerini yükler.</summary>
    private Task GelenFormunuHazirlaAsync()
    {
        GelenDonemleriniEsitle();
        return GelenleriYukle();
    }

    /// <summary>Gelir formunun son seçili kasa dönemi (son veri önbelleği; yeniden kurulan sayfa, Y-2).</summary>
    private const string GelenDonemAnahtari = "gelen-donem";

    /// <summary>Dönem listesini eşitler ve seçili dönemi korur; seçili yoksa oturumun son seçtiği dönem, o da yoksa bugünün dönemi
    /// seçilir. Gelirleri yüklemez.</summary>
    private void GelenDonemleriniEsitle()
    {
        var donemler = _donemler.OrderByDescending(d => d.Start).ToList();
        var hedef = GelenDonem is { } secili && donemler.Contains(secili) ? secili
            : OnbellektenOku<DateOnly>(GelenDonemAnahtari, out var bas) && donemler.FirstOrDefault(d => d.Start == bas) is { } son ? son
            : GelirSecimi.VarsayilanDonem(donemler, Bugun);
        _gelenDonemAtaniyor = true;
        try
        {
            if (!GelenDonemler.SequenceEqual(donemler))
                TakipMetni.Doldur(GelenDonemler, donemler);
            GelenDonem = hedef;
        }
        finally { _gelenDonemAtaniyor = false; }
    }

    /// <summary>Yeniden kurulan sayfa önbellekten gösterildi (kopukken, Y-2): gelir formunun kasa dönemleri ve seçili dönem geri
    /// gelir. Dönemin kayıtlı toplamı bilinmediği için kayıt kapalı kalır (yükleme hatası); başarılı yükleme gelirleri yükler.</summary>
    private void GelenFormunuOnbellektenGoster()
    {
        if (!EditorMu)
            return;
        GelenDonemleriniEsitle();
        _gelenler = Array.Empty<GelenDto>();
        GelenYukleniyor = false;
        GelenYuklemeHatasi = GelenDonem is not null;
        GelenFormunuDoldur();
    }

    private Task GelenleriYukle() => GelenYuklemesi = GelenleriYukleAsync(_gelenHatti.Baslat(), GelenDonem);

    private async Task GelenleriYukleAsync(IstekBileti istek, DonemDto? donem)
    {
        // Web gibi: yanıt gelene kadar hem "yükleniyor" hem "hata" açık; kayıt kapalı kalır.
        _gelenler = Array.Empty<GelenDto>();
        GelenYukleniyor = GelenYuklemeHatasi = donem is not null;
        GelenFormunuDoldur();
        if (donem is null)
            return;
        try
        {
            var liste = await _api.GelenlerAsync(donem.Start);
            if (_gelenHatti.Guncel(istek))
            { _gelenler = liste; GelenYuklemeHatasi = false; }
        }
        catch (Exception) { /* hata bayrağı açık kalır: mevcut toplam bilinmeden kayıt yapılamaz */ }
        finally { if (_gelenHatti.Guncel(istek)) { GelenYukleniyor = false; GelenFormunuDoldur(); } }
    }

    /// <summary>Seçili kanalın kayıtlı dönem toplamı forma dolar (web fill()).</summary>
    private void GelenFormunuDoldur()
    {
        GelenTutar = GelenSecim.Toplam;
        GelenWebPos = GelenSecim.WebPos;
        GelenBilgiYenile();
    }

    private void GelenBilgiYenile()
    {
        var s = GelenSecim;
        GelenBilgi = GelenDonem is null ? (GelenDonemler.Count == 0 ? "Gelir girmek için geçerli kasa dönemi gerekir." : "Kasa dönemi seçin.")
            : GelenYukleniyor ? "Dönem gelirleri yükleniyor…"
            : GelenYuklemeHatasi ? "Dönem gelirleri yüklenemedi. Başka dönem seçip yeniden deneyin; mevcut bilgilerle kayıt yapılamaz."
            : s.SaltOkunur ? $"Bu dönem ve kanal için {s.Sayi} eski gelir kaydı var. Toplam {Bicim.Tl(s.Toplam)} ₺ kasaya dahildir. Geçmiş tutarları korumak için bu grup burada değiştirilemez; yanlışsa grubu silip dönem toplamını yeniden girebilirsiniz."
            : "Buraya seçilen kanalın bu dönemdeki toplam gelirini yazın. Kayıt varsa yeni tutar öncekinin yerine geçer; üzerine eklenmez."
              + (s.Sayi == 1 ? $" Kayıtlı toplam: {Bicim.Tl(s.Toplam)} ₺" + (s.WebPos > 0 ? $", bunun {Bicim.Tl(s.WebPos)} ₺'si web POS" : "") + "." : "");
        OnPropertyChanged(nameof(GelenMevcutToplam));
        OnPropertyChanged(nameof(GelenSaltOkunur));
        OnPropertyChanged(nameof(GelenKaydedilebilir));
        OnPropertyChanged(nameof(GelenSilinecekler));
        OnPropertyChanged(nameof(GelenSilinebilir));
    }

    partial void OnGelenDonemChanged(DonemDto? value)
    {
        _gelenSifirOnayi = false;
        if (value is not null)
            OnbellegeYaz(GelenDonemAnahtari, value.Start);
        if (!_gelenDonemAtaniyor)
            GelenleriYukle();
    }

    partial void OnGelenKanalChanged(string value)
    {
        foreach (var k in GelenKanallari)
            k.Secili = k.Ad == value;
        _gelenSifirOnayi = false;
        GelenFormunuDoldur();
    }

    partial void OnGelenTutarChanged(decimal value)
    {
        _gelenSifirOnayi = false;
        GelenBilgiYenile();
    }

    partial void OnGelenWebPosChanged(decimal value)
    {
        _gelenSifirOnayi = false;
        GelenBilgiYenile();
    }

    private void GelenTemizle()
    {
        _gelenHatti.Birak();
        _gelenler = Array.Empty<GelenDto>();
        _gelenSifirOnayi = false;
        _gelenDonemAtaniyor = true;
        try
        { GelenDonem = null; }
        finally { _gelenDonemAtaniyor = false; }
        GelenYukleniyor = GelenYuklemeHatasi = false;
        GelenKanal = "";
        GelenFormunuDoldur();
    }

    [RelayCommand]
    private Task GelenKaydetAsync() => YurutAsync(async n =>
    {
        if (!EditorMu)
            return;
        if (GelenDonem is not { } donem)
        { Hata = "Kasa dönemi seçin."; return; }
        if (GelenKanal.Length == 0)
        { Hata = "Kanal seçin."; return; }
        if (GelenYukleniyor || GelenYuklemeHatasi)
        { Hata = "Dönem gelirleri yüklenmeden kayıt yapılamaz. Lütfen yeniden deneyin."; return; }
        var secim = GelenSecim;
        if (secim.SaltOkunur)
        { Hata = "Bu eski gelir grubu geçmiş tutarları korumak için değiştirilemez."; return; }
        if (!ParaAyristirici.HepsiGecerli(GelenTutar, GelenWebPos))
        { Hata = ParaAyristirici.GecersizMesaji; return; }
        var yeni = GelenTutar;
        var webPos = GelenWebPos;
        // Değişmez: 0 ≤ web POS ≤ max(toplam, 0); eksi toplam (düzeltme) web POS 0 ile kaydedilebilir.
        if (webPos < 0)
        { Hata = "Web POS kısmı eksi olamaz."; return; }
        if (webPos > Math.Max(yeni, 0))
        { Hata = "Web POS kısmı dönem gelirini aşamaz."; return; }
        if (secim.Sayi == 0 && yeni == 0)
        { Hata = "Dönem toplam gelirini girin."; return; }
        if (secim.Sayi > 0 && yeni == secim.Toplam && webPos == secim.WebPos)
        { GelenBilgi = "Tutar değişmedi."; return; }
        if (secim.Toplam != 0 && yeni == 0 && !_gelenSifirOnayi)
        {
            _gelenSifirOnayi = true;
            GelenBilgi = $"Dönem toplamı {Bicim.Tl(secim.Toplam)} ₺ yerine 0,00 ₺ yapılacak. Onaylamak için yeniden kaydedin.";
            return;
        }
        var kanal = GelenKanal;
        GelenDto sonuc;
        try
        { sonuc = await _api.GelenKaydetAsync(new GelenYaz(donem.Start, kanal, yeni, secim.Surum, secim.Id, webPos)); }
        // contract-6: dönem ve kanalın geliri arada başka oturumda değiştiyse (ya da eklendiyse) 409: ileti gösterilir, dönemin güncel
        // toplamı yeniden yüklenip forma dolar; kullanıcı onu görerek yeniden kaydeder.
        catch (KasaApiException e) when (e.DurumKodu == HttpStatusCode.Conflict)
        {
            if (Gecerli(n))
            { _gelenSifirOnayi = false; await GelenleriYukle(); }
            throw;
        }
        if (!Gecerli(n))
            return;
        _gelenSifirOnayi = false;
        await GelenleriYukle();
        // Yeniden yükleme sürerken oturum değiştiyse kayıt iletisi yeni oturumun formuna yazılmaz.
        if (!Gecerli(n))
            return;
        GelenBilgi = $"Kanal geliri kaydedildi: {kanal} · {donem.Start:dd.MM.yyyy}–{donem.End:dd.MM.yyyy} dönem toplamı {Bicim.Tl(sonuc.TutarTl)} ₺ (önceki {Bicim.Tl(secim.Toplam)} ₺)."
            + (GelenYuklemeHatasi ? " Dönem gelirleri yeniden yüklenemedi; yeni kayıttan önce dönemi yeniden seçin." : "");
    });

    /// <summary>Dönem gelirini siler (docs/specs/2026-11-30-kanal-geliri-silme.md). <paramref name="satirlar"/> (<see cref="GelenSilinecekler"/>)
    /// onay penceresi açılmadan alınır; pencere açıkken seçim ya da satırlar değiştiyse silinmez. Eski yinelenen grupta istek ilk satıra
    /// gider ve grubun bütün kimliklerini taşır; sunucu grubu bütün olarak siler. Sunucu reddederse (kilitli dönem, sürüm, değişmiş grup)
    /// ileti gösterilir ve gelirler yeniden yüklenir; yeniden deneme aynı istek kimliğini kullanır.</summary>
    public Task GelenSilAsync(IReadOnlyList<GelenDto> satirlar, string gerekce, int onayOturumu) => YurutAsync(async n =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (GelenSilinecekler is not { } guncel || !guncel.Select(s => (s.Id, s.Surum)).SequenceEqual(satirlar.Select(s => (s.Id, s.Surum)))
            || GelenDonem is not { } donem)
        { Hata = "Seçili dönem geliri değişti. Dönemi ve kanalı yeniden seçip tekrar deneyin."; return; }
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Silme nedenini yazın."; return; }
        var gelir = satirlar[0];
        var eskiGrup = gelir.EskiYinelenenGrup;
        var g = new GelenSilYaz(Guid.Empty, gelir.Surum, gerekce.Trim(), eskiGrup ? satirlar.Select(s => s.Id).Order().ToList() : null);
        g = g with { IstekId = _gelenSil.Al(new { gelir.Id, g }) };
        try
        { await _api.GelenSilAsync(gelir.Id, g); }
        catch (KasaApiException e) when (e.DurumKodu == HttpStatusCode.Conflict)
        {
            if (Gecerli(n))
                await GelenleriYukle();
            throw;
        }
        if (!Gecerli(n))
            return;
        _gelenSil.Temizle();
        _gelenSifirOnayi = false;
        await GelenleriYukle();
        if (!Gecerli(n))
            return;
        GelenBilgi = eskiGrup
            ? $"Eski gelir grubu silindi: {gelir.Kanal} · {donem.Start:dd.MM.yyyy}–{donem.End:dd.MM.yyyy} {satirlar.Count} kayıt, toplam {Bicim.Tl(satirlar.Sum(s => s.TutarTl))} ₺ kaldırıldı."
            : $"Kanal geliri silindi: {gelir.Kanal} · {donem.Start:dd.MM.yyyy}–{donem.End:dd.MM.yyyy} dönem geliri {Bicim.Tl(gelir.TutarTl)} ₺ kaldırıldı.";
    });
}
