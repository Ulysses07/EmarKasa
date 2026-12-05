using System.Net;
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

    internal sealed class SahteAyar : IYerelYedekAyari { public bool Acik { get; set; } = true; }

    internal sealed class SahteYonetimApi : IYonetimApi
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

    private static readonly byte[] GecerliYedek = YedekZipYardimcisi.Gecerli();
    private static readonly byte[] BozukYedek = [1, 2, 3];

    /// <summary>Klasöre yedek koyar; içerik verilmezse doğrulamadan geçen bir ZIP.</summary>
    private string Koy(string ad, byte[]? icerik = null)
    {
        Directory.CreateDirectory(_klasor);
        var yol = Path.Combine(_klasor, ad);
        File.WriteAllBytes(yol, icerik ?? GecerliYedek);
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

    [Fact]
    public async Task Gelecek_tarihli_yedek_adi_yedegi_durdurmaz()
    {
        Koy(Ad(_saat.UtcNow.AddDays(2)));

        Assert.Equal(YerelYedekSonucu.Alindi, await Servis().DenetleAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bir_gelecek_tarihli_ad_varken_taze_indirilen_en_yeni_sayilir()
    {
        Koy(Ad(_saat.UtcNow.AddDays(2)));
        var servis = Servis();

        Assert.Equal(YerelYedekSonucu.Alindi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        _saat.Ilerlet(DenetimAraligi);

        Assert.Equal(YerelYedekSonucu.Gerekmedi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, _api.Cagri);
        Assert.Equal(_saat.UtcNow - DenetimAraligi, servis.Durum.SonYedek);
    }

    [Fact]
    public async Task Bozuk_en_yeni_yedek_sayilmaz_eski_gecerli_yedege_bakilir()
    {
        Koy(Ad(_saat.UtcNow.AddHours(-1)), BozukYedek);
        Koy(Ad(_saat.UtcNow.AddDays(-2)));
        var servis = Servis();

        Assert.Equal(YerelYedekSonucu.Alindi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(_saat.UtcNow, servis.Durum.SonYedek);
        Assert.Equal(2, servis.Durum.KopyaSayisi);
    }

    [Fact]
    public async Task Bozuk_en_yeni_yedegin_altindaki_gecerli_yedek_tazeyse_indirmez()
    {
        Koy(Ad(_saat.UtcNow.AddHours(-1)), BozukYedek);
        Koy(Ad(_saat.UtcNow.AddHours(-3)));
        var servis = Servis();

        Assert.Equal(YerelYedekSonucu.Gerekmedi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, _api.Cagri);
        Assert.Equal(_saat.UtcNow.AddHours(-3), servis.Durum.SonYedek);
        Assert.Equal(1, servis.Durum.KopyaSayisi);
    }

    [Fact]
    public async Task Bozuk_yedek_budamada_en_eski_sayilir()
    {
        Koy(Ad(_saat.UtcNow.AddHours(-1)), BozukYedek);
        for (var gun = 30; gun >= 2; gun--)
            Koy(Ad(_saat.UtcNow.AddDays(-gun)));

        Assert.Equal(YerelYedekSonucu.Alindi, await Servis().DenetleAsync(TestContext.Current.CancellationToken));

        var dosyalar = Dosyalar();
        Assert.Equal(30, dosyalar.Length);
        Assert.DoesNotContain(Ad(_saat.UtcNow.AddHours(-1)), dosyalar);
        Assert.Contains(Ad(_saat.UtcNow.AddDays(-30)), dosyalar);
        Assert.Contains("kasa-yedek-20261205-091200.zip", dosyalar);
    }

    private static readonly TimeSpan DenetimAraligi = TimeSpan.FromHours(1);

    [Fact]
    public async Task Otuz_gelecek_tarihli_dosya_varken_taze_indirilen_budanmaz()
    {
        for (var i = 1; i <= 30; i++)
            Koy(Ad(_saat.UtcNow.AddDays(10 + i)));
        var servis = Servis();

        Assert.Equal(YerelYedekSonucu.Alindi, await servis.DenetleAsync(TestContext.Current.CancellationToken));

        var dosyalar = Dosyalar();
        Assert.Equal(30, dosyalar.Length);
        Assert.Contains("kasa-yedek-20261205-091200.zip", dosyalar);
        Assert.DoesNotContain(Ad(_saat.UtcNow.AddDays(11)), dosyalar); // budanan, en küçük gelecek tarihli ad
        Assert.Contains(Ad(_saat.UtcNow.AddDays(40)), dosyalar);
        Assert.Equal(_saat.UtcNow, servis.Durum.SonYedek);
    }

    [Fact]
    public async Task Uyari_zamanlayicida_degisiklik_olmasa_da_3_gun_asilinca_yenilenir()
    {
        Koy(Ad(_saat.UtcNow.AddDays(-2)));
        _bos = EnAzBos - 1;
        var servis = Servis();
        var uyariDurumlari = new List<bool>();
        servis.DurumDegisti += (_, _) => uyariDurumlari.Add(servis.UyariGerekli);
        servis.Baslat();

        for (var saat = 0; saat < 30; saat++)
        {
            _saat.Ilerlet(TimeSpan.FromHours(1));
            await servis.SonDenetim;
        }

        Assert.Contains(true, uyariDurumlari);
        servis.Durdur();
    }

    [Fact]
    public async Task Gosterilecek_uyari_hic_yedek_yokken_ilk_metin_yoksa_uc_gun_metni()
    {
        _bos = EnAzBos - 1;
        var servis = Servis();
        await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.True(servis.UyariGerekli);
        Assert.Equal(YerelYedekServisi.IlkUyariMetni, servis.GosterilecekUyariMetni);
        Assert.Equal("Yerel yedek alınamadı. Ayrıntı: Ayarlar → Sürüm ve yedek.", YerelYedekServisi.IlkUyariMetni);

        Koy(Ad(_saat.UtcNow.AddDays(-4)));
        var eskiVar = Servis();
        eskiVar.Baslat();
        await eskiVar.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.True(eskiVar.UyariGerekli);
        Assert.Equal(YerelYedekServisi.UyariMetni, eskiVar.GosterilecekUyariMetni);
        eskiVar.Durdur();
    }

    [Fact]
    public async Task Disk_dolarsa_indirme_ortasinda_bos_yer_iletisi_yazilir()
    {
        _api.HataOncesiYazilan = [9, 9, 9];
        _api.Hata = new IOException("disk", unchecked((int)0x80070070));
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Basarisiz, sonuc);
        Assert.Equal("Bilgisayarda yeterli boş yer yok: yerel yedek için en az 1 GB gerekir.", servis.Durum.SonHata);
        Assert.Empty(Dosyalar());
    }

    [Fact]
    public async Task Abone_istisnasi_yedegi_bozmaz()
    {
        var servis = Servis();
        servis.DurumDegisti += (_, _) => throw new InvalidOperationException("abone bozuk");

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Alindi, sonuc);
        Assert.Equal(["kasa-yedek-20261205-091200.zip"], Dosyalar());
        servis.Acik = false;
    }

    [Fact]
    public async Task Ag_akisi_koparsa_baglanti_iletisi_yazilir()
    {
        _api.HataOncesiYazilan = [9, 9, 9];
        _api.Hata = new HttpIOException(HttpRequestError.ResponseEnded);
        var servis = Servis();

        var sonuc = await servis.DenetleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Basarisiz, sonuc);
        Assert.Equal(Yurutucu.OkumaHataMesaji(new HttpRequestException()), servis.Durum.SonHata);
        Assert.Empty(Dosyalar());
    }

    [Fact]
    public async Task Baslat_ilk_denetimi_2_dakika_sonra_yapar()
    {
        var servis = Servis();
        servis.Baslat();

        _saat.Ilerlet(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(59));
        await servis.SonDenetim;
        Assert.Equal(0, _api.Cagri);

        _saat.Ilerlet(TimeSpan.FromSeconds(1));
        await servis.SonDenetim;
        Assert.Equal(1, _api.Cagri);
        servis.Durdur();
    }

    [Fact]
    public async Task Gunlerce_acik_kalan_uygulamada_her_gun_yedek_alinir()
    {
        var servis = Servis();
        servis.Baslat();

        for (var saat = 0; saat < 72; saat++)
        {
            _saat.Ilerlet(TimeSpan.FromHours(1));
            await servis.SonDenetim;
        }

        Assert.Equal(3, _api.Cagri);
        Assert.Equal(3, Dosyalar().Length);
        servis.Durdur();
    }

    [Fact]
    public async Task Calisamazken_zamanlayici_istek_gondermez()
    {
        _calisabilir = false;
        var servis = Servis();
        servis.Baslat();

        _saat.Ilerlet(TimeSpan.FromHours(5));
        await servis.SonDenetim;

        Assert.Equal(0, _api.Cagri);
        servis.Durdur();
    }

    [Fact]
    public async Task Durdur_zamanlayiciyi_ve_suren_indirmeyi_iptal_eder()
    {
        _api.Bekle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var servis = Servis();
        servis.Baslat();

        var suren = servis.DenetleAsync(TestContext.Current.CancellationToken);
        servis.Durdur();

        Assert.Equal(YerelYedekSonucu.Iptal, await suren);
        Assert.Empty(Dosyalar());
        Assert.False(servis.Durum.Suruyor);

        _saat.Ilerlet(TimeSpan.FromDays(2));
        await servis.SonDenetim;
        Assert.Equal(1, _api.Cagri);
        Assert.Equal(0, _saat.ZamanlayiciSayisi);
    }

    [Fact]
    public async Task Durdurulan_servis_yeniden_baslatilabilir()
    {
        var servis = Servis();
        servis.Baslat();
        servis.Durdur();
        servis.Baslat();

        _saat.Ilerlet(TimeSpan.FromMinutes(2));
        await servis.SonDenetim;

        Assert.Equal(1, _api.Cagri);
        Assert.Equal(1, _saat.ZamanlayiciSayisi);
        servis.Durdur();
    }

    [Fact]
    public async Task Baslat_iki_kez_cagrilinca_tek_zamanlayici()
    {
        var servis = Servis();
        servis.Baslat();
        servis.Baslat();

        _saat.Ilerlet(TimeSpan.FromMinutes(2));
        await servis.SonDenetim;

        Assert.Equal(1, _saat.ZamanlayiciSayisi);
        Assert.Equal(1, _api.Cagri);
        servis.Durdur();
    }

    [Fact]
    public void Baslat_klasoru_tarar_ve_olay_tetikler_indirme_olmasa_da()
    {
        Koy(Ad(_saat.UtcNow.AddHours(-1)));
        var servis = Servis();
        var olay = 0;
        servis.DurumDegisti += (_, _) => olay++;

        servis.Baslat();

        Assert.Equal(1, olay);
        Assert.Equal(1, servis.Durum.KopyaSayisi);
        Assert.NotNull(servis.Durum.SonYedek);
        Assert.Equal(0, _api.Cagri);
        servis.Durdur();
    }

    [Theory]
    [InlineData(4, true, true, true)]    // 4 gün önceki başarı, son deneme hatalı
    [InlineData(2, true, true, false)]   // 2 gün önceki başarı, hatalı
    [InlineData(-1, true, true, true)]   // hiç yedek yok, hatalı
    [InlineData(4, true, false, false)]  // kapalı
    [InlineData(5, false, true, false)]  // 5 gün eski ama hata yok
    public async Task Uyari_yalniz_son_deneme_basarisiz_ve_3_gunden_eskiyse(int yasGun, bool hata, bool acik, bool beklenen)
    {
        if (yasGun >= 0)
            Koy(Ad(_saat.UtcNow.AddDays(-yasGun)));
        var servis = Servis();
        if (hata)
        {
            _api.Hata = new HttpRequestException();
            Assert.Equal(YerelYedekSonucu.Basarisiz, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        }
        else
        {
            servis.Baslat();
            servis.Durdur();
        }
        servis.Acik = acik;

        Assert.Equal(beklenen, servis.UyariGerekli);
    }

    [Fact]
    public void Uyari_metni_sabittir()
    {
        Assert.Equal("Yerel yedek 3 gündür alınamadı. Ayrıntı: Ayarlar → Sürüm ve yedek.", YerelYedekServisi.UyariMetni);
    }

    private static YerelYedekDurumu Durum(bool acik = true, DateTimeOffset? son = null, long? boyut = null, int kopya = 0, bool suruyor = false) =>
        new(acik, son, boyut, kopya, null, suruyor);

    private static readonly TimeZoneInfo Dilim = TimeZoneInfo.CreateCustomTimeZone("UTC+3", TimeSpan.FromHours(3), "UTC+3", "UTC+3");

    [Fact]
    public void Ozet_bugun_dun_ve_tarih()
    {
        var simdi = new DateTimeOffset(2026, 12, 5, 9, 12, 0, TimeSpan.FromHours(3));

        Assert.Equal("Son yerel yedek: bugün 00:05 · 150 MB · 4 kopya",
            YerelYedekServisi.Ozet(Durum(son: new DateTimeOffset(2026, 12, 5, 0, 5, 0, TimeSpan.FromHours(3)), boyut: 150L * 1024 * 1024, kopya: 4), simdi, Dilim));
        Assert.Equal("Son yerel yedek: dün 23:59 · 512 B · 1 kopya",
            YerelYedekServisi.Ozet(Durum(son: new DateTimeOffset(2026, 12, 4, 23, 59, 0, TimeSpan.FromHours(3)), boyut: 512, kopya: 1), simdi, Dilim));
        Assert.Equal("Son yerel yedek: 01.12.2026 10:30 · 512 B · 30 kopya",
            YerelYedekServisi.Ozet(Durum(son: new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.FromHours(3)), boyut: 512, kopya: 30), simdi, Dilim));
        // UTC olarak 4 Aralık 22:00 = yerel 5 Aralık 01:00: gün yerel saate göre bulunur.
        Assert.Equal("Son yerel yedek: bugün 01:00 · 512 B · 1 kopya",
            YerelYedekServisi.Ozet(Durum(son: new DateTimeOffset(2026, 12, 4, 22, 0, 0, TimeSpan.Zero), boyut: 512, kopya: 1), simdi, Dilim));
    }

    [Fact]
    public void Ozet_yedek_yokken()
    {
        Assert.Equal("Henüz yerel yedek yok.", YerelYedekServisi.Ozet(Durum(), _saat.UtcNow, Dilim));
    }

    [Fact]
    public void Ozet_kapaliyken()
    {
        Assert.Equal("Kendiliğinden yerel yedek kapalı.\nHenüz yerel yedek yok.", YerelYedekServisi.Ozet(Durum(acik: false), _saat.UtcNow, Dilim));
    }

    [Fact]
    public void Ozet_suruyorken()
    {
        Assert.Equal("Henüz yerel yedek yok.\nYedek şimdi alınıyor.", YerelYedekServisi.Ozet(Durum(suruyor: true), _saat.UtcNow, Dilim));
    }
}
