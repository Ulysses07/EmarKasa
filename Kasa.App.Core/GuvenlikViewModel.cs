using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;

namespace Kasa.App.Core;

public partial class GuvenlikViewModel(IYonetimApi api, AuthViewModel auth, string? istemciPlatformu = null, YerelYedekServisi? yerelYedek = null) : OturumluViewModel(auth)
{
    private readonly string _platform = IstemciPlatformlari.Normalize(istemciPlatformu);
    public string IndirmeMetni => _platform == IstemciPlatformlari.Ios ? "TestFlight'ı aç" : "Windows sürümlerini aç";
    [ObservableProperty] private string? _sonYayinSurumu;
    /// <summary>Uygulama sürümü. Tek kaynağı depo kökündeki Directory.Build.props'taki KasaSurumu'dur (Kasa.App'te
    /// ApplicationDisplayVersion, burada Version): derleme meta verisinden okunur, kodda sürüm dizesi yoktur. .NET 8 SDK'sının
    /// bilgi sürümüne eklediği "+&lt;commit&gt;" atılır.</summary>
    public static readonly string IstemciSurumu =
        (typeof(GuvenlikViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? throw new InvalidOperationException("Kasa.App.Core derlemesinde AssemblyInformationalVersion yok (KasaSurumu, Directory.Build.props).")).Split('+')[0];
    [ObservableProperty] private string _mevcutSifre = "";
    [ObservableProperty] private string _yeniSifre = "";
    /// <summary>Yeni şifrenin tekrarı: değişim token'ı ve kurtarma kodunu hemen geçersiz kıldığı için yazım hatası hesabı
    /// kilitler; uyuşmazsa istek gönderilmez.</summary>
    [ObservableProperty] private string _yeniSifreTekrar = "";
    /// <summary>"Yeni şifreyi göster" kutusu (yalnız yeni şifre alanları; mevcut şifre maskeli kalır). Başarıda, ekrandan
    /// ayrılınca ve oturum sonunda kapanır: bir sonraki giriş açıkta başlamaz.</summary>
    [ObservableProperty] private bool _yeniSifreyiGoster;
    [ObservableProperty] private string? _kurtarmaKodu;
    [ObservableProperty] private string _surumBilgisi = $"Uygulama {IstemciSurumu}";
    [ObservableProperty] private string _yedekBilgisi = "Yedek durumu henüz alınmadı.";
    /// <summary>Sunucunun yedek hatası ya da rotasyon uyarısı (silinemeyen eski yedek); yoksa null.</summary>
    [ObservableProperty] private string? _yedekUyarisi;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(YedekIptalCommand))]
    private bool _yedekIndiriliyor;
    private CancellationTokenSource? _yedekIptal;
    /// <summary>"Yedek ve sürüm" kartının iletisi ve hatası (sunucu yedeği indirme, sürüm ve yedek durumu okuma). "Hesap güvenliği"
    /// kartının Hata ve Mesaj'ından ayrıdır: ayrı kartlar birbirinin iletisini göstermez (D11).</summary>
    [ObservableProperty] private string? _yedekMesaji;
    [ObservableProperty] private string? _yedekHatasi;
    [ObservableProperty] private bool _guncellemeGerekli;
    [ObservableProperty] private string? _indirmeAdresi;
    /// <summary>Yerel yedek bölümü yalnız servis kayıtlıysa (Windows masaüstü, editör) gösterilir.</summary>
    public bool YerelYedekVar => yerelYedek is not null;
    public string YerelYedekKlasoru => yerelYedek?.Klasor ?? "";
    [ObservableProperty] private bool _yerelYedekAcik;
    [ObservableProperty] private string _yerelYedekBilgisi = "";
    [ObservableProperty] private string? _yerelYedekHatasi;
    private bool _yerelYedekGuncelleniyor;
    /// <summary>Anahtarı kullanıcı değiştirince servise yazılır; <see cref="YerelYedekGuncelle"/> içindeki atama geri yazmaz.</summary>
    partial void OnYerelYedekAcikChanged(bool value)
    {
        if (!_yerelYedekGuncelleniyor && yerelYedek is not null)
            yerelYedek.Acik = value;
    }
    /// <summary>Servisin durumunu ekrana alır (ağ isteği yok). Servis yoksa bir şey yapmaz.</summary>
    public void YerelYedekGuncelle()
    {
        if (yerelYedek is null)
            return;
        var d = yerelYedek.Durum;
        _yerelYedekGuncelleniyor = true;
        try
        {
            YerelYedekAcik = d.Acik;
        }
        finally
        {
            _yerelYedekGuncelleniyor = false;
        }
        YerelYedekBilgisi = YerelYedekServisi.Ozet(d, TimeProvider.System.GetUtcNow(), TimeZoneInfo.Local);
        YerelYedekHatasi = d.SonHata is null ? null : "Son deneme başarısız: " + d.SonHata;
    }
    /// <summary>Servisin durumu değişince (arka plan iş parçacığından olabilir) bildirilir; servis yoksa hiç tetiklenmez.</summary>
    public event EventHandler? YerelYedekDegisti
    {
        add { if (yerelYedek is not null) yerelYedek.DurumDegisti += value; }
        remove { if (yerelYedek is not null) yerelYedek.DurumDegisti -= value; }
    }
    public Task YukleAsync()
    {
        YerelYedekGuncelle();
        return SunucuDurumunuYukleAsync();
    }
    private Task SunucuDurumunuYukleAsync() => YurutAsync(async n =>
    {
        YedekMesaji = null;
        YedekHatasi = null;
        var s = await api.SurumAsync();
        if (!Gecerli(n))
            return;
        var yayin = s.IstemciYayini(_platform);
        GuncellemeGerekli = Version.TryParse(yayin.MinimumIstemci, out var minimum) && minimum > Version.Parse(IstemciSurumu);
        SonYayinSurumu = Version.TryParse(yayin.SonSurum, out var son) ? son.ToString() : null;
        IndirmeAdresi = Uri.TryCreate(yayin.IndirmeAdresi, UriKind.Absolute, out var uri)
            && uri.Scheme == "https" && string.IsNullOrEmpty(uri.UserInfo) ? uri.AbsoluteUri : null;
        var kanal = _platform == IstemciPlatformlari.Ios ? "iOS" : "Windows";
        var yayinMetni = SonYayinSurumu is null ? $"\n{kanal} için yayımlanmış son sürüm bilgisi henüz sağlanmadı." : $"\nYayımlanmış {kanal} sürümü: {SonYayinSurumu}";
        SurumBilgisi = $"Uygulama {IstemciSurumu} · sunucu {s.Surum}" + yayinMetni
            + (GuncellemeGerekli ? "\nKayıtları değiştirmek için uygulamayı güncelleyin." : "")
            + (string.IsNullOrWhiteSpace(yayin.Notlar) ? "" : "\n" + yayin.Notlar);
        var y = await api.YedekDurumuAsync();
        if (!Gecerli(n))
            return;
        YedekBilgisi = $"Otomatik yedek: {(y.OtomatikEtkin ? "açık" : "kapalı")}\nSon yedek: {Zaman(y.SonYedek)}\nSon doğrulama: {Zaman(y.SonDogrulama)}"
            + DiskSatirlari(y) + GeriYuklemeSatirlari(y);
        // Sunucu disk uyarısını (asgari boş alanın altı, toplam boyut sınırı) ve bulunamayan belge uyarısını da verir.
        var uyarilar = new[] { y.Hata, y.RotasyonUyarisi, y.DiskUyarisi, y.BelgeUyarisi }.Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        YedekUyarisi = uyarilar.Count == 0 ? null : string.Join("\n", uyarilar);
    }, hataIsle: hata => YedekHatasi = HataMesaji(hata));
    private static string Zaman(DateTimeOffset? tarih) => tarih?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "Henüz yok";

    /// <summary>Yedek ve veri diskinin boş alanı ve yedeklerin toplam boyutu (GB; eski sunucu göndermezse satır yok). Web (app.js)
    /// ile aynı biçim.</summary>
    public static string DiskSatirlari(YedekDurumuDto y)
    {
        var satirlar = new List<string>();
        if (y.YedekDiskiBosAlanBayt is { } yedek)
            satirlar.Add($"Yedek diski boş alan: {Bicim.Gb(yedek)}");
        if (y.VeriDiskiBosAlanBayt is { } veri)
            satirlar.Add($"Veri diski boş alan: {Bicim.Gb(veri)}");
        if (y.ToplamYedekBayt is { } toplam)
            satirlar.Add($"Yedeklerin toplam boyutu: {Bicim.Gb(toplam)}");
        return satirlar.Count == 0 ? "" : "\n" + string.Join("\n", satirlar);
    }
    /// <summary>Son geri yüklemenin anı ve sunucunun raporu (yapılanlar ve yapılması gerekenler; '• ' ile). Hiç geri yükleme
    /// olmadıysa ya da eski sunucu göndermezse satır yok. Web (app.js) ile aynı metin.</summary>
    public static string GeriYuklemeSatirlari(YedekDurumuDto y)
    {
        if (y.SonGeriYukleme is not { } son)
            return "";
        var satirlar = new List<string> { $"Son geri yükleme: {Zaman(son)}" };
        satirlar.AddRange((y.GeriYuklemeRaporu ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => "• " + m));
        return "\n" + string.Join("\n", satirlar);
    }
    [RelayCommand]
    private Task SifreDegistirAsync() => YurutAsync(async n =>
    {
        Mesaj = null;
        if (string.IsNullOrWhiteSpace(MevcutSifre) || YeniSifre.Length < 12 || YeniSifre.Length > 1024)
        { Hata = "Mevcut şifreyi ve 12–1024 karakterli yeni şifreyi yazın."; return; }
        if (YeniSifre != YeniSifreTekrar)
        { Hata = YeniSifreUyusmazMesaji; return; }
        await api.SifreDegistirAsync(new(MevcutSifre, YeniSifre));
        if (!Gecerli(n))
            return;
        Temizle();
        Mesaj = "Şifre değiştirildi. Yeni şifrenizle giriş yapın.";
    });
    [RelayCommand]
    private Task KurtarmaKoduOlusturAsync() => YurutAsync(async n =>
    {
        Mesaj = null;
        KurtarmaKodu = null;
        if (string.IsNullOrWhiteSpace(MevcutSifre))
        { Hata = "Mevcut şifrenizi yazın."; return; }
        var yanit = await api.KurtarmaKoduOlusturAsync(MevcutSifre);
        if (!Gecerli(n))
            return;
        KurtarmaKodu = yanit.Kod;
        MevcutSifre = "";
        Mesaj = "Bu kod yalnız şimdi gösterilir. Güvenli bir yerde saklayın. Yeni kod önceki kodu geçersiz kılar.";
    });
    public void Temizle() { MevcutSifre = ""; YeniSifre = ""; YeniSifreTekrar = ""; KurtarmaKodu = null; YeniSifreyiGoster = false; }
    /// <summary>Web (app.js) ile aynı ileti.</summary>
    public const string YeniSifreUyusmazMesaji = "Yeni şifreler aynı olmalı.";
    /// <summary>Ekrandan ayrılınca süren yedek indirmesi de iptal edilir; sonucu zaten kullanılmayacaktı. Önce bekleyen işler
    /// geçersiz kılınır, sonra iptal edilir: iptal devamı Cancel() içinde ya da hemen başka iş parçacığında çalışabilir ve
    /// ekran hâlâ geçerliyse ayrılınmış ekrana 'iptal edildi' iletisi yazardı.</summary>
    public void EkrandanAyril() { BekleyenleriIptalEt(); _yedekIptal?.Cancel(); Temizle(); }
    protected override void OturumTemizle() { _yedekIptal?.Cancel(); Temizle(); IndirmeAdresi = null; SonYayinSurumu = null; GuncellemeGerekli = false; YedekBilgisi = "Yedek durumu henüz alınmadı."; YedekUyarisi = null; YedekMesaji = null; YedekHatasi = null; SurumBilgisi = $"Uygulama {IstemciSurumu}"; }
    /// <summary>Yedeği sunucudan belleğe almadan <paramref name="hedef"/>'e yazar. Sunucu yedeği isteğin içinde hazırladığı
    /// için büyük veritabanında dakikalar sürebilir; kullanıcı <see cref="YedekIptalCommand"/> ile vazgeçebilir.
    /// Başarıda indirme bilgisi, hata ya da iptalde null döner (hedefteki yarım içerik çağıranca silinir).</summary>
    public async Task<IndirmeBilgisi?> YedekIndirAsync(Stream hedef)
    {
        IndirmeBilgisi? sonuc = null;
        // Elle indirme sürerken (hata ya da iptalde de) otomatik yerel yedek denetimi atlanır.
        using var elle = yerelYedek?.ElleIndirmeBasladi();
        await YurutAsync(async n =>
        {
            YedekMesaji = null;
            YedekHatasi = null;
            using var iptal = new CancellationTokenSource();
            _yedekIptal = iptal;
            YedekIndiriliyor = true;
            try
            {
                var bilgi = await api.YedekIndirAsync(hedef, iptal.Token);
                if (!Gecerli(n))
                    return;
                sonuc = bilgi;
                YedekMesaji = $"Yedek indirildi ({Bicim.Boyut(bilgi.Boyut)}).";
            }
            catch (OperationCanceledException) when (iptal.IsCancellationRequested) { if (Gecerli(n)) YedekMesaji = "Yedek indirme iptal edildi."; }
            finally { _yedekIptal = null; YedekIndiriliyor = false; }
        }, hataIsle: hata => YedekHatasi = HataMesaji(hata));
        return sonuc;
    }
    [RelayCommand(CanExecute = nameof(YedekIndiriliyor))] private void YedekIptal() => _yedekIptal?.Cancel();
}
