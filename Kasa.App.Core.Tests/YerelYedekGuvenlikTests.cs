using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Güvenlik alanındaki yerel yedek bölümü: servis durumunu gösterir, anahtarı servise yazar, elle indirmeyi bildirir.</summary>
public class YerelYedekGuvenlikTests : IDisposable
{
    private readonly string _klasor = Path.Combine(Path.GetTempPath(), "kasa-yerel-yedek-vm-" + Guid.NewGuid().ToString("N"));
    // 05.12.2026 09:12:00 yerel (UTC+3) = 06:12:00 UTC.
    private readonly ElleSaat _saat = new(new DateTimeOffset(2026, 12, 5, 6, 12, 0, TimeSpan.Zero));
    private readonly YerelYedekServisiTests.SahteYonetimApi _api = new();

    public void Dispose()
    {
        if (Directory.Exists(_klasor))
            Directory.Delete(_klasor, recursive: true);
    }

    private static AuthViewModel Auth() => new(new SahteApi()) { AktifRol = Rol.Editor };

    private YerelYedekServisi Servis(IYerelYedekAyari? ayar = null) =>
        new(_api, ayar ?? new YerelYedekServisiTests.SahteAyar(), _klasor, _saat, () => true, _ => long.MaxValue);

    [Fact]
    public void Yerel_yedek_yoksa_bolum_gizli()
    {
        var vm = new GuvenlikViewModel(_api, Auth());

        vm.YerelYedekGuncelle();

        Assert.False(vm.YerelYedekVar);
        Assert.Equal("", vm.YerelYedekKlasoru);
        Assert.Null(vm.YerelYedekHatasi);
    }

    [Fact]
    public async Task Guncelle_ozet_ve_hatayi_gosterir()
    {
        var servis = Servis();
        var vm = new GuvenlikViewModel(_api, Auth(), yerelYedek: servis);
        Assert.True(vm.YerelYedekVar);
        Assert.Equal(_klasor, vm.YerelYedekKlasoru);

        await servis.DenetleAsync(TestContext.Current.CancellationToken);
        vm.YerelYedekGuncelle();
        Assert.True(vm.YerelYedekAcik);
        Assert.Equal(YerelYedekServisi.Ozet(servis.Durum, TimeProvider.System.GetUtcNow(), TimeZoneInfo.Local), vm.YerelYedekBilgisi);
        Assert.Null(vm.YerelYedekHatasi);

        _api.Hata = new InvalidOperationException("sunucu yok");
        _saat.UtcNow = _saat.UtcNow.AddHours(25);
        await servis.DenetleAsync(TestContext.Current.CancellationToken);
        vm.YerelYedekGuncelle();
        Assert.NotNull(servis.Durum.SonHata);
        Assert.Equal("Son deneme başarısız: " + servis.Durum.SonHata, vm.YerelYedekHatasi);
    }

    [Fact]
    public void Anahtar_kapatilinca_ayar_kapanir()
    {
        var ayar = new YerelYedekServisiTests.SahteAyar();
        var servis = Servis(ayar);
        var vm = new GuvenlikViewModel(_api, Auth(), yerelYedek: servis);
        vm.YerelYedekGuncelle();
        Assert.True(vm.YerelYedekAcik);

        vm.YerelYedekAcik = false;

        Assert.False(ayar.Acik);
        Assert.False(servis.Acik);
    }

    private sealed class SayanAyar : IYerelYedekAyari
    {
        public int Yazma;
        private bool _acik = true;
        public bool Acik { get => _acik; set { Yazma++; _acik = value; } }
    }

    [Fact]
    public void Guncelleme_ayari_geri_yazmaz()
    {
        var ayar = new SayanAyar();
        var servis = Servis(ayar);
        var vm = new GuvenlikViewModel(_api, Auth(), yerelYedek: servis);
        Assert.Equal(0, ayar.Yazma);

        vm.YerelYedekGuncelle();
        ayar.Acik = false;
        ayar.Yazma = 0;
        vm.YerelYedekGuncelle();

        Assert.False(vm.YerelYedekAcik);
        Assert.Equal(0, ayar.Yazma);
    }

    [Fact]
    public async Task Elle_indirme_surerken_otomatik_denetim_atlar()
    {
        var servis = Servis();
        var vm = new GuvenlikViewModel(_api, Auth(), yerelYedek: servis);
        _api.Bekle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var islem = vm.YedekIndirAsync(new MemoryStream());
        while (_api.Cagri == 0)
            await Task.Delay(5, TestContext.Current.CancellationToken);

        Assert.Equal(YerelYedekSonucu.Atlandi, await servis.DenetleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, _api.Cagri);

        _api.Bekle.SetResult();
        Assert.NotNull(await islem);
    }

    [Fact]
    public void Durum_degisimi_olay_olarak_iletilir()
    {
        var servis = Servis();
        var vm = new GuvenlikViewModel(_api, Auth(), yerelYedek: servis);
        var sayi = 0;
        EventHandler isle = (_, _) => sayi++;
        vm.YerelYedekDegisti += isle;

        servis.Acik = false;
        Assert.Equal(1, sayi);

        vm.YerelYedekDegisti -= isle;
        servis.Acik = true;
        Assert.Equal(1, sayi);
    }
}
