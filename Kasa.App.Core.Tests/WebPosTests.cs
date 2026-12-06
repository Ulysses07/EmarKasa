using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core.Tests;

/// <summary>Web POS (docs/specs/2026-12-01-webpos-komisyon-orani.md): dönem gelirinin web POS kısmı ve banka ekstresinde
/// "Web POS oranına göre" dağılımı (masaüstü görünüm modelleri).</summary>
public class WebPosTests
{
    private static readonly DonemDto Hafta = new(new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 27), 2026, 9);

    private static async Task<(IslemlerViewModel Vm, SahteApi Api)> GelirFormu(params GelenDto[] gelirler)
    {
        var api = new SahteApi
        {
            KanallarListe = [new(1, "MEZAT", true, 0, 0m), new(2, "PERAKENDE", true, 1, 0m)],
            DonemlerListe = [Hafta],
            GelenlerListe = gelirler,
        };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac(), zaman: new IslemEditorTests.SabitZaman(new DateOnly(2026, 9, 23)));
        await vm.YukleAsync();
        vm.SecGelenKanalCommand.Execute(vm.GelenKanallari.First(c => c.Ad == "MEZAT"));
        return (vm, api);
    }

    [Fact]
    public async Task Gelir_web_pos_tutariyla_kaydedilir()
    {
        var (vm, api) = await GelirFormu();
        vm.GelenTutar = 1_200_000m;
        vm.GelenWebPos = 1_000_000m;

        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Equal(1, api.GelenKaydetCagri);
        Assert.Equal((1_200_000m, 1_000_000m), (api.SonGelen!.TutarTl, api.SonGelen.WebPosTutarTl));
    }

    [Fact]
    public async Task Web_pos_toplamdan_buyukse_kaydedilmez()
    {
        var (vm, api) = await GelirFormu();
        vm.GelenTutar = 1_000m;
        vm.GelenWebPos = 1_000.01m;

        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Equal("Web POS kısmı dönem gelirini aşamaz.", vm.Hata);
        Assert.Equal(0, api.GelenKaydetCagri);
    }

    [Fact]
    public async Task Gecersiz_web_pos_tutari_gonderilmez()
    {
        var (vm, api) = await GelirFormu();
        vm.GelenTutar = 1_000m;
        vm.GelenWebPos = ParaAyristirici.Gecersiz;

        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Equal(ParaAyristirici.GecersizMesaji, vm.Hata);
        Assert.Equal(0, api.GelenKaydetCagri);
    }

    [Fact]
    public async Task Eksi_donem_geliri_web_pos_sifirken_kaydedilir()
    {
        var (vm, api) = await GelirFormu();
        vm.GelenTutar = -500m;
        vm.GelenWebPos = 0m;

        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Null(vm.Hata);
        Assert.Equal((-500m, 0m), (api.SonGelen!.TutarTl, api.SonGelen.WebPosTutarTl));
    }

    [Theory]
    [InlineData(-500, 100)]
    [InlineData(0, 1)]
    public async Task Eksi_ya_da_sifir_toplamda_web_pos_toplami_asamaz(int tutar, int webPos)
    {
        var (vm, api) = await GelirFormu(new GelenDto(5, Hafta.Start, "PERAKENDE", 1m, KanalId: 2));
        vm.GelenTutar = tutar;
        vm.GelenWebPos = webPos;

        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Equal(0, api.GelenKaydetCagri);
    }

    [Fact]
    public async Task Eksi_web_pos_api_cagrilmadan_reddedilir()
    {
        var (vm, api) = await GelirFormu();
        vm.GelenTutar = 1_000m;
        vm.GelenWebPos = -1m;

        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Equal("Web POS kısmı eksi olamaz.", vm.Hata);
        Assert.Equal(0, api.GelenKaydetCagri);
    }

    [Fact]
    public async Task Yalniz_web_pos_degisince_kayit_yapilir_ikisi_de_ayniysa_tutar_degismedi_denir()
    {
        var (vm, api) = await GelirFormu(new GelenDto(5, Hafta.Start, "MEZAT", 5000m, KanalId: 1, Surum: 3, WebPosTutarTl: 1000m));

        await vm.GelenKaydetCommand.ExecuteAsync(null);
        Assert.Equal(0, api.GelenKaydetCagri);
        Assert.Equal("Tutar değişmedi.", vm.GelenBilgi);

        vm.GelenWebPos = 2000m;
        await vm.GelenKaydetCommand.ExecuteAsync(null);

        Assert.Equal(1, api.GelenKaydetCagri);
        Assert.Equal((5000m, 2000m, 3, 5), (api.SonGelen!.TutarTl, api.SonGelen.WebPosTutarTl, api.SonGelen.Surum, api.SonGelen.Id));
        Assert.DoesNotContain("Tutar değişmedi", vm.GelenBilgi);
    }

    [Fact]
    public async Task Kayitli_satir_secilince_web_pos_forma_dolar_ve_bilgi_satiri_soyler()
    {
        var (vm, _) = await GelirFormu(new GelenDto(5, Hafta.Start, "MEZAT", 1_200_000m, KanalId: 1, WebPosTutarTl: 1_000_000m));

        Assert.Equal((1_200_000m, 1_000_000m), (vm.GelenTutar, vm.GelenWebPos));
        Assert.Contains(", bunun 1.000.000,00 ₺'si web POS", vm.GelenBilgi);

        vm.SecGelenKanalCommand.Execute(vm.GelenKanallari.First(c => c.Ad == "PERAKENDE"));
        Assert.Equal(0m, vm.GelenWebPos);
        Assert.DoesNotContain("web POS", vm.GelenBilgi);
    }

    // ---- Ekstre ----

    internal static readonly DateOnly Aralik = new(2026, 12, 5);
    internal static EkstreOkunanSatir AralikSatiri(int no, string yon = "Cikis", string islem = "Gider")
        => new(no, 1, $"05.12.2026 Hareket {no} 100,00", Aralik, $"Hareket {no}", 100m, yon, islem, "Hareket", "TRY", []);

    internal static EkstreBelgeDto BankaBelgesi(string kaynak, params EkstreOkunanSatir[] satirlar)
        => new(1, 2, kaynak, "Akbank", "Ana hesap", null, "hesap.pdf", DateTimeOffset.UtcNow, [], satirlar, [])
        { YokSayilanlar = [], Atlananlar = [], YenidenOkunabilir = true };

    private static EkstreSatirEditor Editor(string kaynak = "Banka", string islem = "Gider")
        => new(AralikSatiri(1, islem: islem), BankaBelgesi(kaynak, AralikSatiri(1, islem: islem)), [new(1, "TOPTAN", true, 0, 0), new(2, "MEZAT", true, 1, 0)], [], () => { });

    internal static WebPosAyDto AyOlustur(params (int Id, string Ad, decimal Tutar)[] kanallar)
        => new(2026, 12, kanallar.Sum(k => k.Tutar), 3, 5, [.. kanallar.Select(k => new WebPosKanalDto(k.Id, k.Ad, k.Tutar))]);

    private static WebPosAyDto Ay(params (int Id, string Ad, decimal Tutar)[] kanallar) => AyOlustur(kanallar);

    [Fact]
    public void Banka_satirinda_web_pos_orani_secenegi_var_kart_belgesinde_yok()
    {
        Assert.Contains(Editor("Banka").DagilimTurleri, d => (d.Kod, d.Ad) == (DagilimBicimleri.WebPosOrani, "Web POS oranına göre"));
        Assert.DoesNotContain(Editor("Kart", EkstreIslemTurleri.KartHarcama).DagilimTurleri, d => d.Kod == DagilimBicimleri.WebPosOrani);
        Assert.DoesNotContain(Editor("Erp").DagilimTurleri, d => d.Kod == DagilimBicimleri.WebPosOrani);
    }

    [Fact]
    public void Web_pos_orani_yalniz_banka_gelir_gider_satirinda_sunulur()
    {
        var s = Editor();
        bool Var() => s.DagilimTurleri.Any(d => d.Kod == DagilimBicimleri.WebPosOrani);
        Assert.True(Var());

        s.IslemTuru = s.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.Gelir);
        Assert.True(Var());

        // Kart ödemesinde sunucu Otomatik dağılımı zorlar: seçenek sunulmaz.
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);
        s.IslemTuru = s.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.KartOdemesi);
        Assert.False(Var());
        Assert.Equal(DagilimBicimleri.Otomatik, s.DagilimTuru?.Kod);

        s.IslemTuru = s.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.Eslestir);
        Assert.False(Var());

        s.IslemTuru = s.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.Gider);
        Assert.True(Var());
        Assert.Equal(DagilimBicimleri.Otomatik, s.DagilimTurleri[^1].Kod);
    }

    [Fact]
    public void Toplu_uygulama_turu_henuz_secilmemis_banka_satirina_web_pos_oranini_yazar()
    {
        var s = new EkstreSatirEditor(AralikSatiri(1, islem: "Atla"), BankaBelgesi("Banka", AralikSatiri(1, islem: "Atla")),
            [new(1, "TOPTAN", true, 0, 0)], [], () => { });
        Assert.Null(s.IslemTuru);
        s.Secili = true;

        Assert.True(s.TopluUygula(EkstreIslemTurleri.Gider, DagilimBicimleri.WebPosOrani, []));
        Assert.Equal((EkstreIslemTurleri.Gider, DagilimBicimleri.WebPosOrani), (s.IslemTuru?.Kod, s.DagilimTuru?.Kod));
        Assert.Contains(s.DagilimTuru, s.DagilimTurleri);
    }

    [Theory]
    [InlineData("Gider")]
    [InlineData("Gelir")]
    public void Web_pos_orani_satiri_kanalsiz_gonderilir(string tur)
    {
        var s = Editor(islem: tur);
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);

        var (yaz, hatalar) = s.Hazirla();

        Assert.Empty(hatalar);
        Assert.Equal((tur, "WebPosOrani"), (yaz!.IslemTuru, yaz.DagilimTuru));
        Assert.Empty(yaz.Dagilimlar);
        Assert.True(s.WebPosMu);
        Assert.Equal("Web POS oranı", s.TurKanalMetni[(tur.Length + 3)..]);
    }

    [Fact]
    public void Web_pos_oranli_satirda_kanal_payi_gorunmez()
    {
        var s = Editor();
        Assert.True(s.PayGorunur);
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);
        Assert.True(s.DagilimGorunur);
        Assert.False(s.PayGorunur);
    }

    [Fact]
    public void Web_pos_dayanagi_ayin_kanal_tutarlarini_ve_oranlari_gosterir()
    {
        var s = Editor();
        Assert.Null(s.WebPosDayanagi);
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);
        Assert.Null(s.WebPosDayanagi);

        s.WebPosAyi = Ay((1, "TOPTAN", 1_500_000m), (2, "MEZAT", 500_000m));
        Assert.Equal("Aralık 2026 web POS (girilen dönem 3/5): TOPTAN 1.500.000,00 ₺ · MEZAT 500.000,00 ₺ → %75 / %25", s.WebPosDayanagi);

        s.WebPosAyi = Ay((1, "TOPTAN", 1m), (2, "MEZAT", 2m));
        Assert.EndsWith("→ %33,3 / %66,7", s.WebPosDayanagi);

        // Başka aya geçen satırda eski ayın dayanağı gösterilmez.
        s.TarihMetni = "2026-11-30";
        Assert.Null(s.WebPosDayanagi);
    }

    [Fact]
    public void Alinamadi_uyarisi_satirin_tarihi_baska_aya_gecince_kalkar()
    {
        var s = Editor();
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);
        s.WebPosAyiAlinamadiYaz(2026, 12, true);
        Assert.Equal("Web POS dayanağı alınamadı; kayıtta sunucu oranı hesaplar.", s.WebPosDayanagi);

        // Kasım için yanıt henüz gelmedi: Aralık'ın "alınamadı" uyarısı Kasım satırında görünmez.
        s.TarihMetni = "2026-11-30";
        Assert.False(s.WebPosAyiAlinamadi);
        Assert.Null(s.WebPosDayanagi);

        s.TarihMetni = "2026-12-01";
        Assert.True(s.WebPosAyiAlinamadi);
    }

    [Fact]
    public void Web_pos_tutari_olmayan_ayda_dayanak_uyari_verir()
    {
        var s = Editor();
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);

        s.WebPosAyi = new(2026, 12, 0m, 0, 5, []);

        Assert.Equal("Aralık 2026 için web POS tutarı girilmemiş. Önce o ayın haftalık kanal gelirlerine web POS tutarını girin.", s.WebPosDayanagi);
    }
}

public partial class EkstreAktarmaTests
{
    private static EkstreOkunanSatir AralikSatiri(int no, string yon = "Cikis", string islem = "Gider") => WebPosTests.AralikSatiri(no, yon, islem);
    private static EkstreBelgeDto BankaBelgesi(string kaynak, params EkstreOkunanSatir[] satirlar) => WebPosTests.BankaBelgesi(kaynak, satirlar);
    private static WebPosAyDto Ay(params (int Id, string Ad, decimal Tutar)[] kanallar) => WebPosTests.AyOlustur(kanallar);

    private static async Task<(EkstreAktarmaViewModel Vm, SahteApi Finans, Sahte Api)> WebPosVm(
        EkstreBelgeDto belge, WebPosAyDto? ay = null, IReadOnlyList<EkstreKuralOnerisi>? oneriler = null)
    {
        var finans = new SahteApi { KanallarListe = [new(1, "TOPTAN", true, 0, 0), new(2, "MEZAT", true, 1, 0)], WebPosAyi = ay };
        var api = new Sahte { Veri = belge, Oneriler = oneriler ?? [] };
        var vm = new EkstreAktarmaViewModel(api, finans, new FinansTakipTests.Sahte(), new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor });
        await vm.YukleAsync();
        await vm.BelgeAcAsync(1);
        return (vm, finans, api);
    }

    private static void WebPosSec(EkstreSatirEditor s) => s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);

    [Fact]
    public async Task Web_pos_ayi_bir_kez_yuklenir_satir_secilince_dayanak_dolar()
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1), AralikSatiri(2)), Ay((1, "TOPTAN", 1m), (2, "MEZAT", 1m)));

        WebPosSec(vm.Satirlar[0]);
        WebPosSec(vm.Satirlar[1]);
        await vm.WebPosAyiniYukleAsync(vm.Satirlar[0]);
        await vm.WebPosAyiniYukleAsync(vm.Satirlar[1]);

        Assert.Equal([(2026, 12)], finans.WebPosIstekleri);
        Assert.All(vm.Satirlar, s => Assert.StartsWith("Aralık 2026 web POS (girilen dönem 3/5)", s.WebPosDayanagi));
    }

    [Fact]
    public async Task Satirin_tarihi_baska_aya_gecince_o_ayin_dayanagi_istenir()
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)), Ay((1, "TOPTAN", 1m)));
        WebPosSec(vm.Satirlar[0]);
        finans.WebPosAyi = new(2026, 11, 0m, 0, 4, []);

        vm.Satirlar[0].TarihMetni = "2026-11-30";
        await vm.WebPosAyiniYukleAsync(vm.Satirlar[0]);

        Assert.Equal([(2026, 12), (2026, 11)], finans.WebPosIstekleri);
        Assert.StartsWith("Kasım 2026 için web POS tutarı girilmemiş.", vm.Satirlar[0].WebPosDayanagi);
    }

    [Fact]
    public async Task Belge_yenilenince_web_pos_onbellegi_bosalir_ve_web_pos_satirlari_yeniden_yuklenir()
    {
        var oneri = new EkstreKuralOnerisi(1, EkstreHafizaDurumlari.Hazir, [], "Gider", DagilimBicimleri.WebPosOrani, [], "Hafızadan: 2 kez aynı işlendi, son 27.08.2026.",
            new("HAREKET", 2, new(2026, 8, 27), null, null));
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)), Ay((1, "TOPTAN", 1m), (2, "MEZAT", 1m)), [oneri]);

        // Hafıza satırı web POS oranıyla doldurdu: dayanak kendiliğinden istenir.
        Assert.True(vm.Satirlar[0].WebPosMu);
        Assert.Single(finans.WebPosIstekleri);
        Assert.NotNull(vm.Satirlar[0].WebPosDayanagi);

        await vm.YukleAsync();

        Assert.Equal(2, finans.WebPosIstekleri.Count);
    }

    [Fact]
    public async Task Web_pos_ayi_alinamazsa_dayanak_bunu_soyler_kayit_engellenmez()
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)));
        finans.YuklemeHatasi = new HttpRequestException();
        WebPosSec(vm.Satirlar[0]);

        await vm.WebPosAyiniYukleAsync(vm.Satirlar[0]);

        Assert.Equal("Web POS dayanağı alınamadı; kayıtta sunucu oranı hesaplar.", vm.Satirlar[0].WebPosDayanagi);
        Assert.NotNull(vm.Satirlar[0].Hazirla().Yaz);
    }

    [Theory]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(System.Text.Json.JsonException))]
    public async Task Web_pos_ayi_beklenmeyen_hatayla_alinamazsa_dayanak_bunu_soyler_belge_yenilenince_yeniden_denenir(Type hata)
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)), Ay((1, "TOPTAN", 1m)));
        finans.YuklemeHatasi = (Exception)Activator.CreateInstance(hata)!;
        WebPosSec(vm.Satirlar[0]);
        await vm.WebPosAyiniYukleAsync(vm.Satirlar[0]);
        Assert.Equal("Web POS dayanağı alınamadı; kayıtta sunucu oranı hesaplar.", vm.Satirlar[0].WebPosDayanagi);

        // Sunucu düzelse de aynı belgede (her tuş vuruşunda değil) yeniden istenmez; belge yenilenince tekrar denenir.
        var once = finans.WebPosIstekleri.Count;
        finans.YuklemeHatasi = null;
        await vm.WebPosAyiniYukleAsync(vm.Satirlar[0]);
        Assert.Equal(once, finans.WebPosIstekleri.Count);
        Assert.Equal("Web POS dayanağı alınamadı; kayıtta sunucu oranı hesaplar.", vm.Satirlar[0].WebPosDayanagi);

        await vm.YukleAsync();
        await vm.WebPosAyiniYukleAsync(vm.Satirlar[0]);

        Assert.Equal(once + 1, finans.WebPosIstekleri.Count);
        Assert.StartsWith("Aralık 2026 web POS", vm.Satirlar[0].WebPosDayanagi);
    }

    [Fact]
    public async Task Sunucu_kapaliyken_kayitli_alan_her_duzenlendiginde_web_pos_ayi_yeniden_istenmez()
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)));
        finans.YuklemeHatasi = new HttpRequestException();
        var s = vm.Satirlar[0];
        WebPosSec(s);
        await vm.WebPosAyiniYukleAsync(s);
        var once = finans.WebPosIstekleri.Count;

        // Kullanıcı açıklamayı ve tutarı yazarken satır her değişimde bildirilir; başarısız ay yeniden istenmez.
        foreach (var harf in "abcde")
        {
            s.Aciklama += harf;
            s.TutarMetni = "10" + harf;
        }
        await Task.Yield();

        Assert.Equal(once, finans.WebPosIstekleri.Count);
        Assert.Equal("Web POS dayanağı alınamadı; kayıtta sunucu oranı hesaplar.", s.WebPosDayanagi);
    }

    [Fact]
    public async Task Gecersiz_ya_da_eksik_tarihte_web_pos_ayi_istenmez()
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)), Ay((1, "TOPTAN", 1m)));
        var s = vm.Satirlar[0];
        WebPosSec(s);
        await vm.WebPosAyiniYukleAsync(s);
        var once = finans.WebPosIstekleri.Count;

        foreach (var yazim in new[] { "2", "2026", "2026-1", "2026-13-01", "2026-12", "2026-12-0", "0002-12-05", "1999-12-05", "2101-01-01" })
        {
            s.TarihMetni = yazim;
            await vm.WebPosAyiniYukleAsync(s);
        }

        Assert.Equal(once, finans.WebPosIstekleri.Count);
    }

    [Fact]
    public async Task Islem_turu_eslestire_donunce_pay_gorunurlugu_bildirilir()
    {
        var (vm, _, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)));
        var s = vm.Satirlar[0];
        s.DagilimTuru = null;
        var olaylar = new List<string?>();
        s.PropertyChanged += (_, e) => olaylar.Add(e.PropertyName);

        s.IslemTuru = s.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.Eslestir);

        Assert.Contains(nameof(EkstreSatirEditor.PayGorunur), olaylar);
        Assert.False(s.PayGorunur);
    }

    [Fact]
    public async Task Toplu_dagilimda_banka_icin_web_pos_orani_secilebilir_kart_ve_erp_belgesinde_yok()
    {
        var (vm, finans, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1), AralikSatiri(2, "Giris", "Gelir"), AralikSatiri(3)), Ay((1, "TOPTAN", 1m)));
        Assert.Contains(vm.TopluDagilimlar, d => d.Kod == DagilimBicimleri.WebPosOrani);

        foreach (var s in vm.Satirlar.Take(2))
            s.Secili = true;
        vm.TopluTur = vm.TopluTurler.Single(t => t.Kod == EkstreIslemTurleri.Gider);
        vm.TopluDagilim = vm.TopluDagilimlar.Single(d => d.Kod == DagilimBicimleri.WebPosOrani);
        vm.TopluUygulaCommand.Execute(null);

        Assert.Equal([DagilimBicimleri.WebPosOrani, DagilimBicimleri.WebPosOrani, null], vm.Satirlar.Select(s => s.DagilimTuru?.Kod));
        Assert.All(vm.Satirlar.Take(2), s => Assert.Empty(s.Hazirla().Yaz!.Dagilimlar));
        Assert.Equal([(2026, 12)], finans.WebPosIstekleri.Distinct());

        var (kart, _, _) = await WebPosVm(BankaBelgesi("Kart", AralikSatiri(1)) with { KartId = 1 });
        Assert.DoesNotContain(kart.TopluDagilimlar, d => d.Kod == DagilimBicimleri.WebPosOrani);
        var (erp, _, _) = await WebPosVm(BankaBelgesi("Erp", AralikSatiri(1)));
        Assert.DoesNotContain(erp.TopluDagilimlar, d => d.Kod == DagilimBicimleri.WebPosOrani);
    }

    [Fact]
    public async Task Satirdan_web_pos_orani_kurali_olusturulur()
    {
        var (vm, _, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)));
        var s = vm.Satirlar[0];
        WebPosSec(s);

        var kural = s.HatirlanacakKural(vm.Belge!);

        Assert.Equal((EkstreIslemTurleri.Gider, "WebPosOrani"), (kural.IslemTuru, kural.DagilimTuru));
        Assert.Empty(kural.KanalIds);
    }

    [Fact]
    public async Task Kural_onerisi_web_pos_oranini_uygular_hafiza_notu_ve_tablo_metni_bunu_soyler()
    {
        var oneri = new EkstreKuralOnerisi(1, EkstreHafizaDurumlari.Hazir, [], "Gider", DagilimBicimleri.WebPosOrani, [], "Hafızadan: 2 kez aynı işlendi, son 27.08.2026.",
            new("HAREKET", 2, new(2026, 8, 27), null, null));
        var (vm, _, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)), oneriler: [oneri]);
        var s = vm.Satirlar[0];

        Assert.Equal("Gider · Web POS oranı · Hafızadan: 2 kez aynı işlendi, son 27.08.2026.", s.HafizaMetni);
        Assert.Equal("Gider · Web POS oranı", s.TurKanalMetni);
        Assert.True(s.HazirOneri);
        Assert.Empty(s.Hazirla().Yaz!.Dagilimlar);
    }
}
