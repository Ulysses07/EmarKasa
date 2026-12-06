using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core.Tests;

/// <summary>ÇK-05: arama yazarken ~300 ms duraklayınca kendiliğinden çalışır (Enter'daki AraCommand kalır); satır metninde boş banka
/// için "—" yazılmaz, birbirini tekrarlayan durum sözcükleri birleşir.</summary>
public class CekAramaVeSatirTests
{
    private static readonly DateOnly Bugun = new(2026, 9, 25);

    private static async Task<(CekTakipViewModel Vm, CekTakipViewModelTests.Sahte Api, ElleSaat Saat)> Hazirla()
    {
        var saat = new ElleSaat(new DateTimeOffset(2026, 9, 25, 9, 0, 0, TimeSpan.Zero));
        var api = new CekTakipViewModelTests.Sahte { Liste = [CekTakipViewModelTests.Cek(1)] };
        var vm = new CekTakipViewModel(api, new SahteApi(), new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor }, saat);
        await vm.YukleAsync();
        return (vm, api, saat);
    }

    [Fact]
    public async Task Yazma_durunca_300_ms_sonra_tek_arama_yapilir()
    {
        var (vm, api, saat) = await Hazirla();
        var onceki = api.Sorgular.Count;
        vm.Ara = "ah";
        saat.Ilerlet(TimeSpan.FromMilliseconds(200));
        vm.Ara = "ahm";                                   // yeni harf bekleyişi yeniden başlatır
        saat.Ilerlet(TimeSpan.FromMilliseconds(200));
        Assert.Equal(onceki, api.Sorgular.Count);          // son harften bu yana 200 ms: henüz aranmaz
        saat.Ilerlet(TimeSpan.FromMilliseconds(150));
        await Task.Yield();
        Assert.Equal(onceki + 1, api.Sorgular.Count);
        Assert.Equal("ahm", api.Sorgular[^1].Ara);
    }

    [Fact]
    public async Task Enter_hemen_arar_ve_sonraki_bekleme_ayni_sorguyu_tekrar_istemez()
    {
        var (vm, api, saat) = await Hazirla();
        vm.Ara = "ahmet";
        await vm.AraCommand.ExecuteAsync(null);
        var sayi = api.Sorgular.Count;
        saat.Ilerlet(TimeSpan.FromSeconds(1));
        await Task.Yield();
        Assert.Equal(sayi, api.Sorgular.Count);
    }

    [Fact]
    public async Task Hazir_suzgec_aramayi_temizler_ama_bekleyen_aramayi_tetiklemez()
    {
        var (vm, api, saat) = await Hazirla();
        vm.Ara = "ahmet";
        await vm.HazirSuzgecAsync(CekHazirSuzgec.Alinan30);
        var sayi = api.Sorgular.Count;
        saat.Ilerlet(TimeSpan.FromSeconds(1));
        await Task.Yield();
        Assert.Equal(sayi, api.Sorgular.Count);
        Assert.Equal("", vm.Ara);
    }

    [Fact]
    public void Bos_banka_tire_yazmaz()
    {
        var satir = new CekSatiri(CekTakipViewModelTests.Cek(1, no: "777") with { Banka = null }, Bugun);
        Assert.StartsWith("Çek · 777", satir.Ozet);
        Assert.DoesNotContain("—", satir.Ozet);
        var bosluk = new CekSatiri(CekTakipViewModelTests.Cek(1, no: "777") with { Banka = "  " }, Bugun);
        Assert.StartsWith("Çek · 777", bosluk.Ozet);
    }

    [Fact]
    public void Portfoyde_cekin_elde_konumu_tekrar_yazilmaz_baska_konum_yazilir()
    {
        var elde = new CekSatiri(CekTakipViewModelTests.Cek(1), Bugun);
        Assert.Equal("Çek Ziraat · 12345 · portföyde", elde.Ozet);
        var bankada = new CekSatiri(CekTakipViewModelTests.Cek(1) with { Konum = CekKonumlari.BankadaTahsilde }, Bugun);
        Assert.Equal("Çek Ziraat · 12345 · portföyde · Bankada tahsilde", bankada.Ozet);
    }

    [Fact]
    public void Teminatta_konumu_ve_teminat_isareti_tek_sozcuk_olur()
    {
        var satir = new CekSatiri(CekTakipViewModelTests.Cek(1) with { Konum = CekKonumlari.Teminatta, Teminat = true }, Bugun);
        Assert.Equal("Çek Ziraat · 12345 · portföyde · Teminatta", satir.Ozet);
        var yalnizIsaret = new CekSatiri(CekTakipViewModelTests.Cek(1) with { Teminat = true }, Bugun);
        Assert.Equal("Çek Ziraat · 12345 · portföyde · Teminat", yalnizIsaret.Ozet);
    }
}

/// <summary>Yavaş arama isteği sürerken kutu boşaltılırsa eski sonuç boş kutunun altında kalmaz.</summary>
public class CekAramaYarisiTests
{
    private sealed class YavasApi : ICekApi
    {
        private readonly CekTakipViewModelTests.Sahte _temel = new() { Liste = [CekTakipViewModelTests.Cek(1), CekTakipViewModelTests.Cek(2)] };
        public TaskCompletionSource<IReadOnlyList<CekDto>>? AbcKapisi;
        public Task<IReadOnlyList<CekDto>> CeklerAsync(string? yon = null, string? durum = null, string? ara = null, DateOnly? vadeBas = null, DateOnly? vadeSon = null)
            => ara == "abc" && AbcKapisi is { } k ? k.Task : _temel.CeklerAsync(yon, durum, ara, vadeBas, vadeSon);
        public Task<CekDto> CekAsync(int id) => _temel.CekAsync(id);
        public Task<CekOzetDto> CekOzetAsync() => _temel.CekOzetAsync();
        public Task<CekDto> CekKaydetAsync(int? id, CekYaz g) => _temel.CekKaydetAsync(id, g);
        public Task<CekTopluSonuc> CekTopluEkleAsync(CekTopluYaz g) => _temel.CekTopluEkleAsync(g);
        public Task CekSilAsync(int id, CekSilYaz g) => _temel.CekSilAsync(id, g);
        public Task<CekDto> CekHareketEkleAsync(int id, CekHareketYaz g) => _temel.CekHareketEkleAsync(id, g);
        public Task<CekDto> CekHareketGeriAlAsync(int id, CekSilYaz g) => _temel.CekHareketGeriAlAsync(id, g);
    }

    [Fact]
    public async Task Istek_surerken_kutu_bosaltilirsa_eski_sonuc_gosterilmez()
    {
        var saat = new ElleSaat(new DateTimeOffset(2026, 9, 25, 9, 0, 0, TimeSpan.Zero));
        var api = new YavasApi();
        var vm = new CekTakipViewModel(api, new SahteApi(), new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor }, saat);
        await vm.SecYonCommand.ExecuteAsync(vm.YonCipleri.Single(c => c.Kod == CekYonleri.Alinan));
        Assert.Equal(2, vm.Cekler.Count);

        api.AbcKapisi = new();
        vm.Ara = "abc";
        saat.Ilerlet(TimeSpan.FromMilliseconds(350));     // arama başladı, tamamlanmadı
        await Task.Delay(50, TestContext.Current.CancellationToken);
        vm.Ara = "";
        saat.Ilerlet(TimeSpan.FromMilliseconds(350));     // boş kutu için yeni yükleme gerekir
        await Task.Delay(50, TestContext.Current.CancellationToken);
        api.AbcKapisi.SetResult([CekTakipViewModelTests.Cek(1)]);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Equal(2, vm.Cekler.Count);
    }
}
