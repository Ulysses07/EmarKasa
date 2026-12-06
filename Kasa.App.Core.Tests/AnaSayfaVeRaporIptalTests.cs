using System.Globalization;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Ana sayfa: panel, kanal eşikleri ve takip özeti tek istekte ve aynı anlık görüntüden; eski sunucuda eski uçlar.
/// Rapor istekleri iptal edilebilir (yeni yükleme ve ekrandan ayrılma öncekini ağda da bırakır, hata sayılmaz); haftalık
/// raporun veri sağlığı uyarısı görünür; okuma zaman aşımı "sunucuda tamamlanmış olabilir" demez.</summary>
public class AnaSayfaVeRaporIptalTests
{
    private static readonly DateOnly Tarih = new(2026, 9, 28);
    private static AuthViewModel Editor() => new(new SahteApi()) { AktifRol = Rol.Editor };
    private static PanelDto Panel(decimal kasa = 900) => new(kasa, new[] { new KanalBakiyeDto("MEZAT", 600, 1), new KanalBakiyeDto("PERAKENDE", 300, 2) }, 10, -5);
    private static readonly KasaEsikDto Esik = new(1, "MEZAT", 2, 1000, true, 600, true);
    private static TakipOzetDto Ozet(decimal borc = 120) => new(Tarih, borc, 40, Array.Empty<TakipOlayDto>(), new[] { new TakipKanalPayi(1, "MEZAT", borc) });
    private static HaftalikOzetDto Hafta(int gun, string? uyari = null)
    {
        var bas = new DateOnly(2027, 9, gun);
        return new(new(bas, bas.AddDays(6), 2027, 9), Array.Empty<KanalHaftalikDto>(), 0, 0, 0, 900, 0, uyari);
    }

    [Fact]
    public async Task Panel_ana_sayfa_ucundan_tek_istekte_yuklenir_esik_ve_takip_ozeti_ayni_yanittan_gelir()
    {
        var api = new SahteApi { AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), new[] { Esik }, Ozet())) };
        var vm = new PanelViewModel(api) { TakipGunu = 7 };

        await vm.YukleAsync();

        Assert.Equal(new[] { 7 }, api.AnaSayfaIstekleri);
        Assert.True(vm.VeriVar);
        Assert.Equal(900, vm.GuncelKasa);
        Assert.Equal(2, vm.Kanallar.Count);
        Assert.Equal(Esik, Assert.Single(vm.KasaEsikleri!));
        Assert.Equal(120, vm.TakipOzeti!.KartBorcu);
        Assert.Equal(7, vm.TakipOzetiGunu);
    }

    /// <summary>Kasalar'da alt limit uyarısı kanal satırındadır (dökümü Kasa kontrolü sayfasında): bakiye ile uyarı aynı yanıttan gelir.
    /// Kapalı uyarı, limitin üstündeki kanal ve eşiksiz yanıt (eski sunucu) işaret vermez; kart borcu yazılınca işaret kalır.</summary>
    [Fact]
    public async Task Kanal_satiri_alt_limit_isaretini_ayni_yanittan_alir()
    {
        var api = new SahteApi { AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), new[] { Esik, Esik with { KanalId = 2, Kanal = "PERAKENDE", Etkin = false } }, null)) };
        var vm = new PanelViewModel(api);

        await vm.YukleAsync();
        Assert.Equal(new[] { "Alt limitin altında: limit 1.000,00 ₺", "" }, vm.Kanallar.Select(k => k.AltLimitMetni));

        vm.KartBorclariniYansit([new TakipKanalPayi(1, "MEZAT", 50)]);
        Assert.Equal(1000m, vm.Kanallar[0].AltLimit);

        api.AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), new[] { Esik with { EsikAltinda = false } }, null));
        await vm.YukleAsync();
        Assert.All(vm.Kanallar, k => Assert.Null(k.AltLimit));

        api.AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), null, null));
        await vm.YukleAsync();
        Assert.All(vm.Kanallar, k => Assert.Equal("", k.AltLimitMetni));
    }

    [Fact]
    public async Task Takip_ozeti_panel_yanitindan_istek_atmadan_yansir_eski_sunucuda_ve_farkli_gunde_ayrica_istenir()
    {
        var takip = new FinansTakipTests.Sahte { Ozet = Ozet(80) };
        var vm = new TakipOzetViewModel(takip, Editor());

        await vm.PaneldenYukleAsync(Ozet(120), 30);
        Assert.Equal(0, takip.OzetCagri);
        Assert.True(vm.VeriHazir);
        Assert.Contains("120,00", vm.Ozet);
        Assert.Equal(120, vm.KanalKartBorclari!.Single().Tutar);

        await vm.PaneldenYukleAsync(null, 30);                     // eski sunucu: ana sayfa yanıtında özet yok
        Assert.Equal(1, takip.OzetCagri);
        Assert.Contains("80,00", vm.Ozet);

        vm.Gun = 7;                                                 // panel yüklenirken gün değişti: 30 günlük özet yansıtılmaz
        await vm.PaneldenYukleAsync(Ozet(120), 30);
        Assert.Equal(2, takip.OzetCagri);
        Assert.Equal(7, takip.SonOzetGunu);
        Assert.Contains("80,00", vm.Ozet);
    }

    /// <summary>Kasa kontrolü kendi sayfasıdır: her yüklemede geçmişi ve kanal eşiklerini kendi uçlarından ister.</summary>
    [Fact]
    public async Task Kasa_kontrolu_gecmisi_ve_esikleri_kendi_uclarindan_ister()
    {
        var kontrol = new KontrolSahtesi { EsikAltinda = true };
        var vm = new KasaKontrolViewModel(kontrol, Editor());

        await vm.YukleAsync();
        Assert.Equal((1, 1), (kontrol.GecmisCagri, kontrol.EsikCagri));
        Assert.Equal("MEZAT: bakiye 600,00 ₺, alt limit 1.000,00 ₺", vm.EsikUyarilari);
        Assert.True(vm.VeriHazir);

        kontrol.EsikAltinda = false;
        await vm.YukleAsync();
        Assert.Equal((2, 2), (kontrol.GecmisCagri, kontrol.EsikCagri));
        Assert.Equal(KasaKontrolViewModel.EsikAltindaKanalYok, vm.EsikUyarilari);
    }

    [Fact]
    public async Task Yeni_panel_yuklemesi_onceki_istegi_iptal_eder_ekrandan_ayrilinca_istek_birakilir_hata_gosterilmez()
    {
        var belirtecler = new List<CancellationToken>();
        var api = new SahteApi { AnaSayfaGetir = async (_, ct) => { belirtecler.Add(ct); await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); } };
        var vm = new PanelViewModel(api);

        var ilk = vm.YukleAsync();
        var ikinci = vm.YukleAsync();
        Assert.True(belirtecler[0].IsCancellationRequested);
        Assert.False(belirtecler[1].IsCancellationRequested);
        Assert.True(vm.Mesgul);

        vm.EkrandanAyril();
        await Task.WhenAll(ilk, ikinci);

        Assert.True(belirtecler[1].IsCancellationRequested);
        Assert.Null(vm.Hata);
        Assert.False(vm.Mesgul);
        Assert.False(vm.VeriVar);
    }

    [Fact]
    public async Task Iptal_edilen_eski_istegin_gec_yaniti_yeni_paneli_ezmez()
    {
        var eski = new TaskCompletionSource<AnaSayfaDto>();
        var cagri = 0;
        var api = new SahteApi { AnaSayfaGetir = (_, _) => ++cagri == 1 ? eski.Task : Task.FromResult(new AnaSayfaDto(Panel(500), null, null)) };
        var vm = new PanelViewModel(api);

        var ilk = vm.YukleAsync();
        await vm.YukleAsync();
        eski.SetResult(new AnaSayfaDto(Panel(900), new[] { Esik }, Ozet()));   // sahte iptali dinlemese de sonuç uygulanmaz
        await ilk;

        Assert.Equal(500, vm.GuncelKasa);
        Assert.Null(vm.KasaEsikleri);
        Assert.Null(vm.TakipOzeti);
        Assert.True(vm.VeriVar);
    }

    [Fact]
    public async Task Haftalik_rapor_iptal_belirteciyle_istenir_ve_veri_sagligi_uyarisini_gosterir()
    {
        CancellationToken gorulen = default;
        var api = new SahteApi { HaftalikGetir = ct => { gorulen = ct; return Task.FromResult<IReadOnlyList<HaftalikOzetDto>>(new[] { Hafta(20), Hafta(27, "Rapor ufkunun (30.09.2027) ötesinde 1 kayıt var.") }); } };
        var vm = new HaftalikViewModel(api);

        await vm.YukleAsync();

        Assert.True(gorulen.CanBeCanceled);
        Assert.Equal("Rapor ufkunun (30.09.2027) ötesinde 1 kayıt var.", vm.VeriSagligiUyarisi);

        api.HaftalikGetir = _ => Task.FromResult<IReadOnlyList<HaftalikOzetDto>>(new[] { Hafta(20), Hafta(27) });
        await vm.YukleAsync();
        Assert.Null(vm.VeriSagligiUyarisi);

        // Hata son başarılı raporu silmez (tasarım 2026-10-02 §3): veri eski işaretlenir.
        api.HaftalikGetir = _ => Task.FromException<IReadOnlyList<HaftalikOzetDto>>(new HttpRequestException());
        await vm.YukleAsync();
        Assert.Null(vm.VeriSagligiUyarisi);
        Assert.True(vm.VeriVar);
        Assert.True(vm.VeriEski);
        Assert.Equal(2, vm.Donemler.Count);
    }

    /// <summary>"Dağılım bekleyen" yalnız tutar sıfırdan farklı dönemde görünür (her satırda "0,00 ₺" yazmaz); tutar
    /// uygulamanın para biçimiyle (Bicim.Tl, tr-TR) yazılır, iş parçacığı kültürüne bağlı değildir.</summary>
    [Fact]
    public async Task Haftalik_satiri_dagilim_bekleyen_tutari_yalniz_sifir_degilken_gosterir()
    {
        var onceki = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var api = new SahteApi { HaftalikGetir = _ => Task.FromResult<IReadOnlyList<HaftalikOzetDto>>(new[] { Hafta(6), Hafta(13) with { DagilimBekleyenTutar = 1234.5m, KasaSonucu = 75m }, Hafta(20) with { DagilimBekleyenTutar = -40m } }) };
            var vm = new HaftalikViewModel(api);

            await vm.YukleAsync();

            // HF-01: istemci en yeniden eskiye sıralar; sunucunun döndürdüğü sıra (6, 13, 20) ekranda ters (20, 13, 6).
            Assert.Equal(3, vm.Donemler.Count);
            Assert.True(vm.Donemler[0].DagilimBekliyor);
            Assert.Equal("Dağılım bekleyen: -40,00 ₺", vm.Donemler[0].DagilimBekleyenMetni);
            Assert.True(vm.Donemler[1].DagilimBekliyor);
            Assert.Equal("Dağılım bekleyen: 1.234,50 ₺", vm.Donemler[1].DagilimBekleyenMetni);
            Assert.False(vm.Donemler[2].DagilimBekliyor);
            Assert.Equal(new DateOnly(2027, 9, 13), vm.Donemler[1].Donem.Start);
            Assert.Equal(75m, vm.Donemler[1].KasaSonucu);
        }
        finally { CultureInfo.CurrentCulture = onceki; }
    }

    [Fact]
    public async Task Haftalik_ekrandan_ayrilinca_istek_iptal_edilir()
    {
        CancellationToken gorulen = default;
        var api = new SahteApi { HaftalikGetir = async ct => { gorulen = ct; await Task.Delay(Timeout.Infinite, ct); return Array.Empty<HaftalikOzetDto>(); } };
        var vm = new HaftalikViewModel(api);

        var yukleme = vm.YukleAsync();
        vm.EkrandanAyril();
        await yukleme;

        Assert.True(gorulen.IsCancellationRequested);
        Assert.Null(vm.Hata);
        Assert.False(vm.Mesgul);
    }

    [Fact]
    public async Task Rapor_okumasinin_zaman_asimi_islem_tamamlanmis_olabilir_demez()
    {
        var vm = new PanelViewModel(new SahteApi { YuklemeHatasi = new TimeoutException(KasaZamanAsimlari.Ileti) });

        await vm.YukleAsync();

        Assert.Contains("zamanında yanıt vermedi", vm.Hata);
        Assert.DoesNotContain("tamamlanmış olabilir", vm.Hata);
        Assert.DoesNotContain("ulaşılamadı", vm.Hata);
    }

    // IST4: eşik isteği başarısızsa bakiye karşılaştırma geçmişi yine görünür, eşik hatası kendi alanında gösterilir.
    [Fact]
    public async Task Esikler_yuklenemezse_gecmis_gorunur_ve_esik_hatasi_ayri_gosterilir()
    {
        var kontrol = new KontrolSahtesi { EsikHatasi = new KasaApiException(System.Net.HttpStatusCode.ServiceUnavailable, "Veritabanı meşgul.") };
        var vm = new KasaKontrolViewModel(kontrol, Editor());

        await vm.YukleAsync();

        Assert.True(vm.VeriHazir);
        Assert.Null(vm.Hata);
        Assert.Equal("Kanal uyarıları yüklenemedi: Veritabanı meşgul.", vm.EsikHatasi);
        Assert.Null(vm.EsikUyarilari);

        kontrol.EsikHatasi = null;
        await vm.YukleAsync();
        Assert.Null(vm.EsikHatasi);
        Assert.Equal(KasaKontrolViewModel.EsikAltindaKanalYok, vm.EsikUyarilari);
    }

    [Fact]
    public async Task Takip_ozeti_yuklenemezse_panel_bakiyeleri_gorunur_hata_takip_alaninda_kalir()
    {
        // Birleşik uç özetsiz döndü (ya da 5xx sonrası panel ucundan geldi): özet kendi ucundan istenir ve başarısız olur.
        var panel = new PanelViewModel(new SahteApi { AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), null, null)) });
        var takip = new TakipOzetViewModel(new FinansTakipTests.Sahte { OzetHatasi = new KasaApiException(System.Net.HttpStatusCode.InternalServerError) }, Editor());

        await panel.YukleAsync();
        await takip.PaneldenYukleAsync(panel.TakipOzeti, panel.TakipOzetiGunu);
        panel.KartBorclariniYansit(takip.KanalKartBorclari);   // hiç başarılı özet yok: borç bilgisi yok

        Assert.True(panel.VeriVar);
        Assert.Null(panel.Hata);
        Assert.Equal(900, panel.GuncelKasa);
        Assert.Equal(new[] { 600m, 300m }, panel.Kanallar.Select(k => k.Bakiye));
        Assert.All(panel.Kanallar, k => Assert.Equal("Kart borcu bilgisi alınmadı.", k.KartBorcuMetni));
        Assert.False(takip.VeriHazir);
        Assert.Equal("Sunucu işlemi tamamlayamadı. Lütfen yeniden deneyin.", takip.Hata);
    }

    /// <summary>Kasalar alt bölümleri (takip özeti, çekler) her başarılı panel yüklemesinden sonra yenilenir. Kendi
    /// yüklemeleri hata verirse son verileri kalır ve eski işaretlenir; kanal satırlarındaki kart borçları da (panelin yeni kanal
    /// satırlarına) son başarılı takip özetinden yazılır. Panelin kendi hatasında (panel soluk) alt bölümler de eski işaretlenir.</summary>
    [Fact]
    public async Task Kasalar_alt_bolumleri_panel_yuklendikce_yenilenir_kendi_hatalarinda_son_veriyi_ve_kart_borclarini_korur()
    {
        var api = new SahteApi { AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), new[] { Esik }, null)) };
        var panel = new PanelViewModel(api);
        var takipApi = new FinansTakipTests.Sahte { Ozet = Ozet(120) };
        var cekApi = new CekTakipViewModelTests.Sahte();
        var takip = new TakipOzetViewModel(takipApi, Editor());
        var cekler = new CekOzetViewModel(cekApi, Editor());
        panel.AltBolumleriBagla(takip, cekler);

        await panel.YukleAsync();
        await panel.AltBolumYuklemesi;
        Assert.Equal((1, 1), (takipApi.OzetCagri, cekApi.OzetSayisi));
        Assert.Equal(120m, panel.Kanallar[0].KartBorcu);
        Assert.NotNull(cekler.Ozet);

        takipApi.OzetHatasi = new HttpRequestException();
        cekApi.OzetHatasi = new HttpRequestException();
        await panel.YukleAsync();                                   // panel başarılı; alt bölümlerin kendi yüklemesi hata verir
        await panel.AltBolumYuklemesi;

        Assert.Equal((2, 2), (takipApi.OzetCagri, cekApi.OzetSayisi));
        Assert.Equal(120m, panel.Kanallar[0].KartBorcu);
        Assert.Contains("120,00", takip.Ozet);
        Assert.Equal(120m, Assert.Single(takip.KanalKartBorclari!).Tutar);
        Assert.All(new OturumluViewModel[] { takip, cekler }, vm =>
        {
            Assert.True(vm.VeriEski);
            Assert.True(vm.GovdeGorunur);
            Assert.NotNull(vm.Hata);
        });
        Assert.NotNull(cekler.Ozet);

        // Gün seçimi de (takip ucundan) hata verirse kanal satırlarındaki kart borçları silinmez.
        takip.Gun = 7;
        await takip.YukleAsync();
        Assert.Equal(120m, panel.Kanallar[0].KartBorcu);

        takipApi.OzetHatasi = null;
        takipApi.Ozet = Ozet(80);
        await takip.YukleAsync();
        Assert.Equal(80m, panel.Kanallar[0].KartBorcu);
        Assert.False(takip.VeriEski);

        // Panelin kendi yüklemesi hata verince (panel kartları soluk) alt bölümler de eski işaretlenir; verileri ve borçlar kalır.
        api.AnaSayfaGetir = (_, _) => Task.FromException<AnaSayfaDto>(new HttpRequestException());
        await panel.YukleAsync();
        Assert.True(panel.VeriEski);
        Assert.All(new OturumluViewModel[] { takip, cekler }, vm => Assert.True(vm.VeriEski));
        Assert.Equal(80m, panel.Kanallar[0].KartBorcu);
        Assert.NotNull(cekler.Ozet);
    }

    /// <summary>Ekran denemesi H-1: Kasalar sayfası yeniden kurulunca (menüden dönüş) panel ve alt bölümleri (takip özeti, çekler)
    /// aynı oturumun son verisini eski (soluk) gösterir; panel ve alt bölümlerin yüklemesi hata verse de.</summary>
    [Fact]
    public async Task Kasalar_yeniden_kurulunca_panel_ve_alt_bolumler_son_veriyi_gosterir()
    {
        var auth = Editor();
        var api = new SahteApi { AnaSayfaGetir = (_, _) => Task.FromResult(new AnaSayfaDto(Panel(), new[] { Esik }, Ozet())) };
        var cekApi = new CekTakipViewModelTests.Sahte();
        (PanelViewModel Panel, TakipOzetViewModel Takip, CekOzetViewModel Cekler) Kur()
        {
            var p = new PanelViewModel(api, auth: auth);
            var t = new TakipOzetViewModel(new FinansTakipTests.Sahte { OzetHatasi = new HttpRequestException() }, auth);
            var c = new CekOzetViewModel(cekApi, auth);
            p.AltBolumleriBagla(t, c);
            return (p, t, c);
        }
        var ilk = Kur();
        await ilk.Panel.YukleAsync();
        await ilk.Panel.AltBolumYuklemesi;
        api.AnaSayfaGetir = (_, _) => Task.FromException<AnaSayfaDto>(new HttpRequestException());
        cekApi.OzetHatasi = new HttpRequestException();

        var (panel, takip, cekler) = Kur();
        await panel.YukleAsync();

        Assert.True(panel.VeriVar);
        Assert.True(panel.VeriEski);
        Assert.Equal(900, panel.GuncelKasa);
        Assert.Equal(120m, panel.Kanallar[0].KartBorcu);
        Assert.Contains("120,00", takip.Ozet);
        Assert.NotNull(cekler.Ozet);
        Assert.All(new OturumluViewModel[] { takip, cekler }, vm =>
        {
            Assert.True(vm.VeriEski);
            Assert.True(vm.GovdeGorunur);
        });
    }

    private sealed class KontrolSahtesi : IKasaKontrolApi
    {
        public int GecmisCagri, EsikCagri;
        public Exception? EsikHatasi, GecmisHatasi;
        public bool EsikAltinda;
        public IReadOnlyList<KasaKontrolDto> Gecmis = Array.Empty<KasaKontrolDto>();
        public Task<IReadOnlyList<KasaKontrolDto>> KasaKontrolleriAsync() { GecmisCagri++; return GecmisHatasi is { } e ? Task.FromException<IReadOnlyList<KasaKontrolDto>>(e) : Task.FromResult(Gecmis); }
        public Task<IReadOnlyList<KasaEsikDto>> KasaEsikleriAsync() { EsikCagri++; return EsikHatasi is { } e ? Task.FromException<IReadOnlyList<KasaEsikDto>>(e) : Task.FromResult<IReadOnlyList<KasaEsikDto>>(new[] { Esik with { EsikAltinda = EsikAltinda } }); }
        public Task<KasaEsikDto> KasaEsigiKaydetAsync(int kanalId, KasaEsikYaz girdi) => throw new NotSupportedException();
        public Task<KasaKontrolOnizlemeDto> KasaKontrolOnizleAsync(KasaKontrolOnizle girdi) => throw new NotSupportedException();
        public Task<KasaKontrolDto> KasaKontrolKaydetAsync(KasaKontrolYaz girdi) => throw new NotSupportedException();
        public Task<KasaKontrolDto> KasaKontrolAciklaAsync(int id, KasaKontrolAciklamaYaz girdi) => throw new NotSupportedException();
        public Task KasaKontrolSilAsync(int id, KasaKontrolSilYaz girdi) => Task.CompletedTask;
        public Task<KasaKontrolSonrasiDto> KasaKontrolSonrasiAsync(int id) => throw new NotSupportedException();
        public Task<KasaHareketleriDto> KasaHareketleriAsync(DateOnly? baslangic = null, DateOnly? bitis = null, int? kanalId = null) => throw new NotSupportedException();
        public Task<IReadOnlyList<DenetimOlayDto>> DegisiklikGecmisiAsync(DateOnly? baslangic = null, DateOnly? bitis = null, string? varlik = null, int? oncekiId = null, int? adet = null) => throw new NotSupportedException();
        public Task<KartMasrafOnizlemeDto> KartMasrafOnizleAsync(int kartId, KartMasrafYaz girdi) => throw new NotSupportedException();
        public Task<KartTakipDto> KartMasrafKaydetAsync(int kartId, KartMasrafYaz girdi) => throw new NotSupportedException();
    }
}
