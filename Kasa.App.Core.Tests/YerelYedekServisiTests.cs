using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Yerel yedek servisi: ne zaman indirir, doğrular, adlandırır, budar; hata ve iptalde klasörü temiz bırakır.</summary>
public class YerelYedekServisiTests : IDisposable
{
    private readonly string _klasor = Path.Combine(Path.GetTempPath(), "kasa-yerel-yedek-" + Guid.NewGuid().ToString("N"));
    // 05.12.2026 09:12:00 yerel (UTC+3) = 06:12:00 UTC.
    private readonly ElleSaat _saat = new(new DateTimeOffset(2026, 12, 5, 6, 12, 0, TimeSpan.Zero));
    private readonly SahteYonetimApi _api = new();
    private readonly SahteAyar _ayar = new();
    private bool _calisabilir = true;
    private long? _bos = EnAzBos * 10;
    private const long EnAzBos = YerelYedekServisi.EnAzBosAlan;

    public void Dispose()
    {
        if (Directory.Exists(_klasor))
            Directory.Delete(_klasor, recursive: true);
        if (File.Exists(_klasor))
            File.Delete(_klasor);
    }

    private sealed class SahteAyar : IYerelYedekAyari { public bool Acik { get; set; } = true; }

    private sealed class SahteYonetimApi : IYonetimApi
    {
        public int Cagri;
        public byte[] Bayt = YedekZipYardimcisi.Gecerli();
        public Exception? Hata;
        public byte[]? HataOncesiYazilan;
        public TaskCompletionSource? Bekle;

        public async Task<IndirmeBilgisi> YedekIndirAsync(Stream hedef, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Cagri);
            if (HataOncesiYazilan is { } kisim)
                await hedef.WriteAsync(kisim, cancellationToken);
            if (Bekle is { } b)
                await b.Task.WaitAsync(cancellationToken);
            if (Hata is { } h)
                throw h;
            await hedef.WriteAsync(Bayt, cancellationToken);
            return new IndirmeBilgisi("yedek.zip", "application/zip", Bayt.Length);
        }

        public Task SifreDegistirAsync(SifreDegistirYaz g) => throw new NotImplementedException();
        public Task<KurtarmaKoduDto> KurtarmaKoduOlusturAsync(string mevcutSifre) => throw new NotImplementedException();
        public Task SifreKurtarAsync(SifreKurtarYaz g) => throw new NotImplementedException();
        public Task<SurumDto> SurumAsync() => throw new NotImplementedException();
        public Task<YedekDurumuDto> YedekDurumuAsync() => throw new NotImplementedException();
        public Task<IndirmeBilgisi> BelgeIndirAsync(int belgeId, Stream hedef, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task BelgeSilAsync(int belgeId, string? gerekce = null) => throw new NotImplementedException();
        public Task<IndirmeBilgisi> DisariAktarAsync(DateOnly baslangic, DateOnly bitis, string? kanal, string bicim, Stream hedef, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<BelgeDto>> BelgelerAsync(int alisId, bool silinenler = false) => throw new NotImplementedException();
        public Task<BelgeDto> BelgeYukleAsync(int alisId, string dosyaAdi, string icerikTuru, byte[] icerik, int? odemeId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private YerelYedekServisi Servis() => new(_api, _ayar, _klasor, _saat, () => _calisabilir, _ => _bos);

    private static string Ad(DateTimeOffset yerelUtc) =>
        "kasa-yedek-" + yerelUtc.ToOffset(TimeSpan.FromHours(3)).ToString("yyyyMMdd-HHmmss") + ".zip";

    private string Koy(string ad, byte[]? icerik = null)
    {
        Directory.CreateDirectory(_klasor);
        var yol = Path.Combine(_klasor, ad);
        File.WriteAllBytes(yol, icerik ?? [1, 2, 3]);
        return yol;
    }

    private string[] Dosyalar() => Directory.Exists(_klasor)
        ? Directory.GetFiles(_klasor).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray()
        : [];

    [Fact]
    public async Task Hic_yedek_yokken_indirir_dogrular_ve_adlandirir()
    {
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Alindi, sonuc);
        Assert.Equal(["kasa-yedek-20261205-091200.zip"], Dosyalar());
        Assert.Equal(1, servis.Durum.KopyaSayisi);
        Assert.Null(servis.Durum.SonHata);
        Assert.Equal(_saat.UtcNow, servis.Durum.SonYedek);
        Assert.Equal(_api.Bayt.Length, servis.Durum.SonBoyut);
        Assert.False(servis.Durum.Suruyor);
    }

    [Fact]
    public async Task Son_yedek_24_saatten_yeniyse_indirmez()
    {
        Koy(Ad(_saat.UtcNow.AddHours(-23)));

        var sonuc = await Servis().DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Gerekmedi, sonuc);
        Assert.Equal(0, _api.Cagri);
    }

    [Fact]
    public async Task Son_yedek_24_saatten_eskiyse_yeniden_indirir()
    {
        Koy(Ad(_saat.UtcNow.AddHours(-25)));

        var sonuc = await Servis().DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Alindi, sonuc);
        Assert.Equal(2, Dosyalar().Length);
    }

    [Fact]
    public async Task Kapaliyken_indirmez()
    {
        _ayar.Acik = false;

        Assert.Equal(YerelYedekSonucu.Atlandi, await Servis().DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, _api.Cagri);
    }

    [Fact]
    public async Task Calisamazken_indirmez()
    {
        _calisabilir = false;

        Assert.Equal(YerelYedekSonucu.Atlandi, await Servis().DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, _api.Cagri);
    }

    [Fact]
    public async Task Elle_indirme_surerken_indirmez_bitince_indirir()
    {
        var servis = Servis();
        var elle = servis.ElleIndirmeBasladi();

        Assert.Equal(YerelYedekSonucu.Atlandi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        elle.Dispose();
        elle.Dispose();

        Assert.Equal(YerelYedekSonucu.Alindi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ayni_anda_iki_denetim_tek_indirme()
    {
        _api.Bekle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servis = Servis();

        var birinci = servis.DenetleAsync(TestContext.Current.CancellationToken);
        var ikinci = await servis.DenetleAsync(TestContext.Current.CancellationToken);
        _api.Bekle.SetResult();

        Assert.Equal(YerelYedekSonucu.Atlandi, ikinci);
        Assert.Equal(YerelYedekSonucu.Alindi, await birinci);
        Assert.Equal(1, _api.Cagri);
    }

    [Fact]
    public async Task Bozuk_indirme_yedek_sayilmaz()
    {
        _api.Bayt = [1, 2, 3, 4, 5];
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Basarisiz, sonuc);
        Assert.StartsWith("İndirilen yedek doğrulanamadı: ", servis.Durum.SonHata);
        Assert.Empty(Dosyalar());
        Assert.Equal(0, servis.Durum.KopyaSayisi);
    }

    [Fact]
    public async Task Sunucu_hatasinda_dosya_kalmaz()
    {
        _api.HataOncesiYazilan = [9, 9, 9];
        _api.Hata = new HttpRequestException();
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Basarisiz, sonuc);
        Assert.Equal(Yurutucu.OkumaHataMesaji(new HttpRequestException()), servis.Durum.SonHata);
        Assert.Empty(Dosyalar());
    }

    [Fact]
    public async Task Iptal_edilirse_dosya_kalmaz_ve_hata_degismez()
    {
        _api.HataOncesiYazilan = [9, 9, 9];
        _api.Bekle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var iptal = new CancellationTokenSource();
        var servis = Servis();

        var is_ = servis.DenetleAsync(iptal.Token);
        iptal.Cancel();
        var sonuc = await is_;

        Assert.Equal(YerelYedekSonucu.Iptal, sonuc);
        Assert.Empty(Dosyalar());
        Assert.Null(servis.Durum.SonHata);
        Assert.False(servis.Durum.Suruyor);
    }

    [Fact]
    public async Task Bos_alan_1_GB_altindaysa_indirmez()
    {
        _bos = EnAzBos - 1;
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Basarisiz, sonuc);
        Assert.Equal("Bilgisayarda yeterli boş yer yok: yerel yedek için en az 1 GB gerekir.", servis.Durum.SonHata);
        Assert.Equal(0, _api.Cagri);
    }

    [Fact]
    public async Task Bilinmeyen_bos_alan_indirmeyi_engellemez()
    {
        _bos = null;

        Assert.Equal(YerelYedekSonucu.Alindi, await Servis().DenetleAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task En_yeni_30_kopya_kalir()
    {
        for (var gun = 30; gun >= 1; gun--)
            Koy(Ad(_saat.UtcNow.AddDays(-gun)));
        var enEski = Ad(_saat.UtcNow.AddDays(-30));

        var sonuc = await Servis().DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Alindi, sonuc);
        var dosyalar = Dosyalar();
        Assert.Equal(30, dosyalar.Length);
        Assert.DoesNotContain(enEski, dosyalar);
        Assert.Contains("kasa-yedek-20261205-091200.zip", dosyalar);
    }

    [Fact]
    public async Task Kalipa_uymayan_dosyalara_dokunulmaz()
    {
        Koy("notlar.txt");
        Koy("kasa-yedek-eski.zip");
        for (var gun = 40; gun >= 1; gun--)
            Koy(Ad(_saat.UtcNow.AddDays(-gun)));

        await Servis().DenetleAsync(TestContext.Current.CancellationToken);

        var dosyalar = Dosyalar();
        Assert.Contains("notlar.txt", dosyalar);
        Assert.Contains("kasa-yedek-eski.zip", dosyalar);
        Assert.Equal(32, dosyalar.Length);
    }

    [Fact]
    public async Task Yarim_kalmis_part_dosyalari_silinir_ve_yedek_sayilmaz()
    {
        Koy("kasa-yedek-20261201-101010.zip.part");
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Alindi, sonuc);
        Assert.Equal(1, servis.Durum.KopyaSayisi);
        Assert.Equal(["kasa-yedek-20261205-091200.zip"], Dosyalar());
    }

    [Fact]
    public async Task Klasor_yoksa_olusturulur()
    {
        Assert.False(Directory.Exists(_klasor));

        Assert.Equal(YerelYedekSonucu.Alindi, await Servis().DenetleAsync(TestContext.Current.CancellationToken));
        Assert.True(Directory.Exists(_klasor));
    }

    [Fact]
    public async Task Klasor_yerinde_dosya_varsa_yazilamadi_hatasi()
    {
        File.WriteAllBytes(_klasor, [1]);
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Basarisiz, sonuc);
        Assert.Equal("Yedek klasörüne yazılamadı: " + _klasor, servis.Durum.SonHata);
        Assert.False(servis.Durum.Suruyor);
    }

    [Fact]
    public async Task Onceki_hata_taze_yedek_gorulunce_temizlenir()
    {
        _api.Bayt = [1];
        var servis = Servis();
        await servis.DenetleAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(servis.Durum.SonHata);

        Koy(Ad(_saat.UtcNow.AddHours(-1)));

        Assert.Equal(YerelYedekSonucu.Gerekmedi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Null(servis.Durum.SonHata);
    }

    [Fact]
    public async Task DurumDegisti_indirme_basinda_ve_sonunda_tetiklenir()
    {
        var servis = Servis();
        var suruyorDegerleri = new List<bool>();
        servis.DurumDegisti += (_, _) => suruyorDegerleri.Add(servis.Durum.Suruyor);

        await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.True(suruyorDegerleri.Count >= 2);
        Assert.True(suruyorDegerleri[0]);
        Assert.False(suruyorDegerleri[^1]);
    }

    [Fact]
    public void Acik_ozelligi_ayara_yazar_ve_olay_tetikler()
    {
        var servis = Servis();
        var olay = 0;
        servis.DurumDegisti += (_, _) => olay++;

        servis.Acik = false;

        Assert.False(_ayar.Acik);
        Assert.False(servis.Durum.Acik);
        Assert.Equal(1, olay);
        Assert.Equal(0, _api.Cagri);
    }

    [Fact]
    public void Ayar_varsayilan_acik_kapatinca_isaret_dosyasi_olusur_acinca_silinir()
    {
        var ayar = new DosyaYerelYedekAyari(_klasor);
        var isaret = Path.Combine(_klasor, "yerel-yedek-kapali");

        Assert.True(ayar.Acik);

        ayar.Acik = false;
        Assert.True(File.Exists(isaret));
        Assert.False(ayar.Acik);
        Assert.False(new DosyaYerelYedekAyari(_klasor).Acik);

        ayar.Acik = true;
        Assert.False(File.Exists(isaret));
        Assert.True(new DosyaYerelYedekAyari(_klasor).Acik);
    }

    [Fact]
    public void Ayar_yazilamazsa_deger_bellekte_kalir()
    {
        File.WriteAllBytes(_klasor, [1]);
        var ayar = new DosyaYerelYedekAyari(_klasor);

        ayar.Acik = false;

        Assert.False(ayar.Acik);
    }
}
