using System.Globalization;
using System.Text.RegularExpressions;
using Kasa.ApiClient;

namespace Kasa.App.Core;

public enum YerelYedekSonucu { Alindi, Gerekmedi, Atlandi, Basarisiz, Iptal }

/// <summary>Yerel yedeğin anlık görüntüsü: son geçerli kopyanın zamanı ve boyutu, klasördeki kopya sayısı, son hata, sürüyor mu.</summary>
public sealed record YerelYedekDurumu(bool Acik, DateTimeOffset? SonYedek, long? SonBoyut, int KopyaSayisi, string? SonHata, bool Suruyor);

/// <summary>
/// Sunucu yedek ZIP'ini bu bilgisayardaki klasöre kendiliğinden indirir: en yeni geçerli kopya 24 saatten eskiyse indirir, indirileni
/// doğrular (<see cref="YedekDogrulama"/>), son 30 kopyayı tutar. Yalnız <c>kasa-yedek-yyyyMMdd-HHmmss.zip</c> (yerel saat) ve
/// <c>.part</c> adlı dosyalara dokunur. Zamanlayıcıyı kendisi kurar (<see cref="Baslat"/>: ilk denetim 2 dakika sonra, sonra saatte bir); <see cref="DenetleAsync"/> her çağrıda karar verir.
/// </summary>
public sealed partial class YerelYedekServisi
{
    public const int SaklananKopya = 30;
    public const long EnAzBosAlan = 1L << 30;
    public static readonly TimeSpan Siklik = TimeSpan.FromHours(24);
    public static readonly TimeSpan IlkBekleme = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan DenetimAraligi = TimeSpan.FromHours(1);
    public static readonly TimeSpan UyariSuresi = TimeSpan.FromDays(3);
    public const string UyariMetni = "Yerel yedek 3 gündür alınamadı. Ayrıntı: Ayarlar → Sürüm ve yedek.";
    public const string IlkUyariMetni = "Yerel yedek alınamadı. Ayrıntı: Ayarlar → Sürüm ve yedek.";

    private const string AdBicimi = "yyyyMMdd-HHmmss";
    private const string BosYerIletisi = "Bilgisayarda yeterli boş yer yok: yerel yedek için en az 1 GB gerekir.";

    [GeneratedRegex(@"^kasa-yedek-\d{8}-\d{6}\.zip$")]
    private static partial Regex YedekAdi();

    [GeneratedRegex(@"^kasa-yedek-\d{8}-\d{6}\.zip\.part$")]
    private static partial Regex GeciciAd();

    private readonly IYonetimApi _api;
    private readonly IYerelYedekAyari _ayar;
    private readonly TimeProvider _zaman;
    private readonly Func<bool> _calisabilir;
    private readonly Func<string, long?> _bosAlan;
    private readonly object _kilit = new();
    private YerelYedekDurumu _durum;
    private int _denetliyor;
    private int _elleSayisi;
    private ITimer? _zamanlayici;
    private CancellationTokenSource? _kaynak;
    // Doğrulanmış yedeklerin sonucu (ad → boyut, değişme zamanı, geçerli mi): her dosya oturumda bir kez okunur; boyutu ya da
    // zamanı değişirse yeniden doğrulanır. _kilit altında.
    private readonly Dictionary<string, (long Boyut, DateTime Degisme, bool Gecerli)> _dogrulananlar = new(StringComparer.OrdinalIgnoreCase);

    public YerelYedekServisi(IYonetimApi api, IYerelYedekAyari ayar, string klasor, TimeProvider zaman,
        Func<bool> calisabilir, Func<string, long?>? bosAlan = null)
    {
        _api = api;
        _ayar = ayar;
        Klasor = klasor;
        _zaman = zaman;
        _calisabilir = calisabilir;
        _bosAlan = bosAlan ?? VarsayilanBosAlan;
        _durum = new YerelYedekDurumu(ayar.Acik, null, null, 0, null, false);
    }

    /// <summary>%USERPROFILE%\Emar Kasa Yedekleri; deneme için KASA_YEREL_YEDEK_DIZINI doluysa o klasör.</summary>
    public static string VarsayilanKlasor
    {
        get
        {
            var ortam = Environment.GetEnvironmentVariable("KASA_YEREL_YEDEK_DIZINI");
            return string.IsNullOrWhiteSpace(ortam)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Emar Kasa Yedekleri")
                : ortam;
        }
    }

    public string Klasor { get; }

    /// <summary>Ayara yazar ve <see cref="DurumDegisti"/>'ni tetikler; indirme başlatmaz.</summary>
    public bool Acik
    {
        get => _ayar.Acik;
        set
        {
            _ayar.Acik = value;
            Guncelle(d => d with { Acik = _ayar.Acik }, zorla: true);
        }
    }

    public YerelYedekDurumu Durum
    {
        get
        {
            lock (_kilit)
                return _durum with { Acik = _ayar.Acik };
        }
    }

    /// <summary>Zamanlayıcının başlattığı son denetim (testler bekler); henüz denetim yoksa tamamlanmış görev.</summary>
    internal Task SonDenetim { get; private set; } = Task.CompletedTask;

    /// <summary>Kendiliğinden yedek açık, son deneme başarısız ve (hiç yedek yok ya da) son yedek 3 günden eskiyse. Uygulama günlerce
    /// kapalı kaldığı için yedeğin eski olması tek başına arıza sayılmaz: açılınca ilk denetim yedeği alır.</summary>
    public bool UyariGerekli
    {
        get
        {
            var d = Durum;
            return d.Acik && d.SonHata is not null && (d.SonYedek is not { } son || _zaman.GetUtcNow() - son > UyariSuresi);
        }
    }

    /// <summary>Uyarıda şimdi gösterilecek metin: hiç yedek alınamamışsa "3 gündür" denemez, <see cref="IlkUyariMetni"/> gösterilir.</summary>
    public string GosterilecekUyariMetni => Durum.SonYedek is null ? IlkUyariMetni : UyariMetni;

    /// <summary>Herhangi bir iş parçacığında gelebilir.</summary>
    public event EventHandler? DurumDegisti;

    /// <summary>Elle yedek indirilirken (Ayarlar'daki "Yedeği indir") denetim bekler; dönen nesne atılınca devam eder.</summary>
    public IDisposable ElleIndirmeBasladi()
    {
        Interlocked.Increment(ref _elleSayisi);
        return new ElleIndirme(this);
    }

    private sealed class ElleIndirme(YerelYedekServisi servis) : IDisposable
    {
        private int _bitti;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _bitti, 1) == 0)
                Interlocked.Decrement(ref servis._elleSayisi);
        }
    }

    /// <summary>Zamanlayıcıyı kurar (ilk denetim <see cref="IlkBekleme"/> sonra, sonra <see cref="DenetimAraligi"/> aralıkla), klasörü
    /// tarayıp durumu bildirir. Çalışırken tekrar çağrılırsa ikinci zamanlayıcı kurulmaz.</summary>
    public void Baslat()
    {
        lock (_kilit)
        {
            if (_zamanlayici is not null)
                return;
            _kaynak = new CancellationTokenSource();
            _zamanlayici = _zaman.CreateTimer(ZamanlayiciGeri, null, IlkBekleme, DenetimAraligi);
        }
        // Arayüz iş parçacığından çağrılır: ZIP okunmaz, yalnız bu oturumda bozuk bulunanlar atlanır; doğrulama ilk denetimdedir.
        var tarama = Tara(dogrula: false);
        Guncelle(d => d with { SonYedek = tarama.SonYedek, SonBoyut = tarama.SonBoyut, KopyaSayisi = tarama.Kopya }, zorla: true);
    }

    /// <summary>Zamanlayıcıyı kapatır ve süren indirmeyi iptal eder; sonra <see cref="Baslat"/> yeniden kurar.</summary>
    public void Durdur()
    {
        ITimer? zamanlayici;
        CancellationTokenSource? kaynak;
        lock (_kilit)
        {
            zamanlayici = _zamanlayici;
            kaynak = _kaynak;
            _zamanlayici = null;
            _kaynak = null;
        }
        zamanlayici?.Dispose();
        // Kaynak atılmaz: süren bir denetim .Token'a bakıyor olabilir; zamanlayıcısız CTS'in serbest bırakılacak bir kaynağı yok.
        kaynak?.Cancel();
    }

    private void ZamanlayiciGeri(object? durum) => SonDenetim = GuvenliDenetleAsync();

    private async Task GuvenliDenetleAsync()
    {
        try
        {
            await DenetleAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine("Yerel yedek denetimi başarısız: " + e);
        }
        // Sonuç ne olursa olsun abonelere haber verilir: aynı hata sürerken durum değişmez ama 3 günlük eşik zamanla aşılır
        // ve "bugün/dün" metni eskir.
        Guncelle(d => d, zorla: true);
    }

    /// <summary>Çağıranın belirteci ile <see cref="Durdur"/>'un belirteci birlikte geçerlidir.</summary>
    public async Task<YerelYedekSonucu> DenetleAsync(CancellationToken iptal = default)
    {
        if (!_calisabilir() || !Acik)
            return YerelYedekSonucu.Atlandi;
        if (Volatile.Read(ref _elleSayisi) > 0 || Interlocked.CompareExchange(ref _denetliyor, 1, 0) != 0)
            return YerelYedekSonucu.Atlandi;
        CancellationTokenSource? bagli = null;
        try
        {
            CancellationTokenSource? kaynak;
            lock (_kilit)
                kaynak = _kaynak;
            if (kaynak is not null)
                iptal = (bagli = CancellationTokenSource.CreateLinkedTokenSource(iptal, kaynak.Token)).Token;
            return await CalistirAsync(iptal).ConfigureAwait(false);
        }
        finally
        {
            bagli?.Dispose();
            Volatile.Write(ref _denetliyor, 0);
        }
    }

    /// <summary>Durum satırları: kapalıysa uyarı satırı, son yedek (ya da "yok") ve sürüyorsa "şimdi alınıyor"; satır sonu karakteriyle birleşir.</summary>
    public static string Ozet(YerelYedekDurumu d, DateTimeOffset simdi, TimeZoneInfo dilim)
    {
        var satirlar = new List<string>(3);
        if (!d.Acik)
            satirlar.Add("Kendiliğinden yerel yedek kapalı.");
        if (d.SonYedek is not { } son)
            satirlar.Add("Henüz yerel yedek yok.");
        else
        {
            var yerel = TimeZoneInfo.ConvertTime(son, dilim);
            var bugun = TimeZoneInfo.ConvertTime(simdi, dilim).Date;
            var gun = yerel.Date == bugun ? "bugün"
                : yerel.Date == bugun.AddDays(-1) ? "dün"
                : yerel.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            satirlar.Add($"Son yerel yedek: {gun} {yerel.ToString("HH:mm", CultureInfo.InvariantCulture)} · {Bicim.Boyut(d.SonBoyut ?? 0)} · {d.KopyaSayisi} kopya");
        }
        if (d.Suruyor)
            satirlar.Add("Yedek şimdi alınıyor.");
        return string.Join('\n', satirlar);
    }

    private async Task<YerelYedekSonucu> CalistirAsync(CancellationToken iptal)
    {
        var tarama = Tara(dogrula: true);
        if (tarama.SonYedek is { } son && _zaman.GetUtcNow() - son is { } yas && yas >= TimeSpan.Zero && yas < Siklik)
        {
            Guncelle(d => d with { SonYedek = tarama.SonYedek, SonBoyut = tarama.SonBoyut, KopyaSayisi = tarama.Kopya, SonHata = null });
            return YerelYedekSonucu.Gerekmedi;
        }
        Guncelle(d => d with { SonYedek = tarama.SonYedek, SonBoyut = tarama.SonBoyut, KopyaSayisi = tarama.Kopya });

        GeciciDosyalariSil();

        if (_bosAlan(Klasor) is { } bos && bos < EnAzBosAlan)
        {
            Guncelle(d => d with { SonHata = BosYerIletisi });
            return YerelYedekSonucu.Basarisiz;
        }

        string? gecici = null;
        YerelYedekSonucu sonuc;
        string? hata = null;
        try
        {
            Directory.CreateDirectory(Klasor);
            Guncelle(d => d with { Suruyor = true });

            var ad = "kasa-yedek-" + TimeZoneInfo.ConvertTime(_zaman.GetUtcNow(), _zaman.LocalTimeZone).ToString(AdBicimi, CultureInfo.InvariantCulture) + ".zip";
            var kalici = Path.Combine(Klasor, ad);
            gecici = kalici + ".part";

            await using (var akis = new FileStream(gecici, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _api.YedekIndirAsync(akis, iptal).ConfigureAwait(false);
                // Adlandırmadan önce diske yazılır: yeniden adlandırmadan hemen sonra elektrik kesilirse sıfırlarla dolu "taze" yedek kalmaz.
                akis.Flush(flushToDisk: true);
            }

            var neden = YedekDogrulama.Dogrula(gecici);
            if (neden is null)
            {
                File.Move(gecici, kalici, overwrite: true);
                gecici = null;
                DogrulamayiKaydet(ad, true);
                Buda();
                sonuc = YerelYedekSonucu.Alindi;
            }
            else
            {
                hata = "İndirilen yedek doğrulanamadı: " + neden;
                sonuc = YerelYedekSonucu.Basarisiz;
            }
        }
        catch (OperationCanceledException) when (iptal.IsCancellationRequested)
        {
            sonuc = YerelYedekSonucu.Iptal;
        }
        catch (Exception e)
        {
            sonuc = YerelYedekSonucu.Basarisiz;
            hata = e switch
            {
                // HttpIOException, IOException'dan türer ama ağ hatasıdır; klasör hatasıyla karıştırılmaz.
                HttpIOException => Yurutucu.OkumaHataMesaji(new HttpRequestException(e.Message, e)),
                IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) => BosYerIletisi,
                IOException or UnauthorizedAccessException => "Yedek klasörüne yazılamadı: " + Klasor,
                _ => Yurutucu.OkumaHataMesaji(e),
            };
        }

        if (gecici is not null)
            DosyaSilmeyiDene(gecici);

        var yeni = Tara(dogrula: true);
        Guncelle(d => d with
        {
            SonYedek = yeni.SonYedek,
            SonBoyut = yeni.SonBoyut,
            KopyaSayisi = yeni.Kopya,
            SonHata = sonuc == YerelYedekSonucu.Iptal ? d.SonHata : hata,
            Suruyor = false,
        });
        return sonuc;
    }

    private readonly record struct Tarama(DateTimeOffset? SonYedek, long? SonBoyut, int Kopya);

    private List<string> YedekAdlari()
    {
        try
        {
            if (!Directory.Exists(Klasor))
                return [];
            var adlar = Directory.EnumerateFiles(Klasor).Select(Path.GetFileName).OfType<string>().Where(a => YedekAdi().IsMatch(a)).ToList();
            adlar.Sort(StringComparer.Ordinal);
            adlar.Reverse();
            // Saati 1 saatten fazla ileri görünen adlar (saat/dilim hatası, elle kopya) "en eski" sayılır: ne en yeni kopya olur
            // ne de taze indirileni budatır.
            var sinir = TimeZoneInfo.ConvertTime(_zaman.GetUtcNow(), _zaman.LocalTimeZone).DateTime + TimeSpan.FromHours(1);
            var gelecek = adlar.Where(a => AdZamani(a) is { } z && z > sinir).ToHashSet();
            // Doğrulamadan geçemediği bilinen yedekler de en eski sayılır: en yeni kopya olmaz, budamada önce silinir.
            var bozuk = adlar.Where(a => BilinenGecerlilik(a) == false).ToHashSet();
            return [.. adlar.Where(a => !gelecek.Contains(a) && !bozuk.Contains(a)), .. adlar.Where(a => gelecek.Contains(a) && !bozuk.Contains(a)), .. adlar.Where(bozuk.Contains)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static DateTime? AdZamani(string ad) =>
        DateTime.TryParseExact(ad["kasa-yedek-".Length..^".zip".Length], AdBicimi, CultureInfo.InvariantCulture, DateTimeStyles.None, out var z) ? z : null;

    /// <summary>Klasördeki en yeni geçerli yedeği bulur. <paramref name="dogrula"/> açıkken adaylar en yeniden başlayarak ilk geçerli
    /// yedeğe kadar doğrulanır (sonuç dosya başına bir kez); kapalıyken ZIP okunmaz, yalnız bozuk olduğu bilinenler atlanır. Kopya
    /// sayısına bozuk olduğu bilinenler girmez.</summary>
    private Tarama Tara(bool dogrula)
    {
        var adlar = YedekAdlari();
        DateTimeOffset? son = null;
        long? sonBoyut = null;
        foreach (var ad in adlar)
        {
            if (AdZamani(ad) is not { } yerel)
                continue;
            if (dogrula ? !Gecerli(ad) : BilinenGecerlilik(ad) == false)
                continue;
            try
            {
                sonBoyut = new FileInfo(Path.Combine(Klasor, ad)).Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            son = new DateTimeOffset(yerel, _zaman.LocalTimeZone.GetUtcOffset(yerel));
            break;
        }
        return new Tarama(son, sonBoyut, adlar.Count(a => BilinenGecerlilik(a) != false));
    }

    /// <summary>Bu oturumda doğrulanmış ve o zamandan beri değişmemiş yedeğin sonucu; doğrulanmadıysa ya da değiştiyse null.</summary>
    private bool? BilinenGecerlilik(string ad)
    {
        if (DosyaImzasi(ad) is not { } imza)
            return null;
        lock (_kilit)
            return _dogrulananlar.TryGetValue(ad, out var k) && k.Boyut == imza.Boyut && k.Degisme == imza.Degisme ? k.Gecerli : null;
    }

    /// <summary>Yedek doğrulamadan geçiyor mu; sonuç dosya değişmedikçe yeniden hesaplanmaz. Okunamayan dosya (kilitli, silinmiş) bu
    /// sefer geçersiz sayılır ama sonucu saklanmaz.</summary>
    private bool Gecerli(string ad)
    {
        if (BilinenGecerlilik(ad) is { } bilinen)
            return bilinen;
        try
        {
            var gecerli = YedekDogrulama.Dogrula(Path.Combine(Klasor, ad)) is null;
            DogrulamayiKaydet(ad, gecerli);
            return gecerli;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void DogrulamayiKaydet(string ad, bool gecerli)
    {
        if (DosyaImzasi(ad) is not { } imza)
            return;
        lock (_kilit)
            _dogrulananlar[ad] = (imza.Boyut, imza.Degisme, gecerli);
    }

    private (long Boyut, DateTime Degisme)? DosyaImzasi(string ad)
    {
        try
        {
            var bilgi = new FileInfo(Path.Combine(Klasor, ad));
            return bilgi.Exists ? (bilgi.Length, bilgi.LastWriteTimeUtc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void GeciciDosyalariSil()
    {
        try
        {
            if (!Directory.Exists(Klasor))
                return;
            foreach (var yol in Directory.EnumerateFiles(Klasor).Where(y => GeciciAd().IsMatch(Path.GetFileName(y))).ToList())
                DosyaSilmeyiDene(yol);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Buda()
    {
        foreach (var ad in YedekAdlari().Skip(SaklananKopya))
            DosyaSilmeyiDene(Path.Combine(Klasor, ad));
    }

    private static void DosyaSilmeyiDene(string yol)
    {
        try
        {
            File.Delete(yol);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static long? VarsayilanBosAlan(string klasor)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(klasor))!).AvailableFreeSpace;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Durumu değiştirir; değiştiyse (ya da zorla) olayı kilit dışında tetikler.</summary>
    private void Guncelle(Func<YerelYedekDurumu, YerelYedekDurumu> degistir, bool zorla = false)
    {
        bool degisti;
        lock (_kilit)
        {
            var yeni = degistir(_durum);
            degisti = yeni != _durum;
            _durum = yeni;
        }
        if (degisti || zorla)
        {
            try
            {
                DurumDegisti?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception e)
            {
                // Bir abonenin hatası yedeği bozmaz.
                System.Diagnostics.Debug.WriteLine("YerelYedekServisi.DurumDegisti abonesi hata verdi: " + e);
            }
        }
    }
}
