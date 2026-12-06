using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Core.Kodlar;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kasa.Api.Tests;

/// <summary>Ekstre satırında web POS oranına göre kanal dağılımı (docs/specs/2026-12-01-webpos-komisyon-orani.md, kural 1–5).
/// Testlerin "bugün"ü 1 Aralık 2026'dır.</summary>
public class WebPosOraniTests
{
    private static readonly DateOnly Bugun = new(2026, 12, 1);
    private static readonly DateOnly Aralik = new(2026, 12, 1);
    private static readonly DateOnly Kasim = new(2026, 11, 23);
    // 1 Aralık'tan hemen önceki dönem: 30 Kasım Pazartesi tek günlük bir dönemdir (23–29 Kasım haftası ondan önce biter).
    private static readonly DateOnly Kasim30 = new(2026, 11, 30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static KasaWebFactory Fabrika() => KasaWebFactory.Sabit(Bugun);

    private static async Task<HttpClient> Editor(KasaWebFactory f)
    {
        var c = await f.EditorClientAsync();
        (await c.PutAsJsonAsync("/api/ayarlar", new { takipBaslangic = new DateOnly(2026, 11, 1), kasaAcilisDevri = 0m }, Ct)).EnsureSuccessStatusCode();
        return c;
    }

    /// <summary>Kanal kimliğine göre sıralı ilk iki kanal.</summary>
    private static async Task<(int Id, string Ad)[]> Kanallar(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/kanallar", Ct)).EnumerateArray()
            .Select(k => (Id: k.GetProperty("id").GetInt32(), Ad: k.GetProperty("ad").GetString()!)).OrderBy(k => k.Id).ToArray();

    private static async Task WebPos(HttpClient c, DateOnly donem, string kanal, decimal webPos)
    {
        var r = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = donem, kanal, tutarTl = webPos, webPosTutarTl = webPos }, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
    }

    private static EkstreOkunanSatir Okunan(int no, DateOnly tarih, decimal tutar, string yon = "Cikis", string tur = "Gider") =>
        new(no, 1, "WEBPOS KOMISYON " + no, tarih, "WEBPOS KOMISYON " + no, tutar, yon, tur, "Hareket", "TRY", []);

    private static async Task<EkstreBelgeDto> Belge(KasaWebFactory f, HttpClient c, string kaynak, params EkstreOkunanSatir[] satirlar)
    {
        int id;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KasaDbContext>();
            var d = new EkstreBelgeEntity
            {
                Kaynak = kaynak,
                Banka = "Akbank",
                HesapAdi = kaynak == EkstreKaynaklari.Banka ? "İş hesabı" : "",
                DosyaAdi = "test.pdf",
                DosyaOzeti = Guid.NewGuid().ToString(),
                Yuklendi = f.Saat!.GetUtcNow().ToUnixTimeMilliseconds(),
                SatirlarJson = JsonSerializer.Serialize(satirlar),
                UyarilarJson = "[]"
            };
            db.EkstreBelgeler.Add(d);
            db.SaveChanges();
            id = d.Id;
        }
        return (await c.GetFromJsonAsync<EkstreBelgeDto>($"/api/ekstre-aktar/{id}", Ct))!;
    }

    private static EkstreSatirYaz Satir(int no, DateOnly tarih, decimal tutar, string tur = EkstreIslemTurleri.Gider, IReadOnlyList<KanalPayYaz>? dagilim = null) =>
        new(no, tarih, "WEBPOS KOMISYON " + no, tutar, tur, DagilimBicimleri.WebPosOrani, dagilim ?? []);

    private static Task<HttpResponseMessage> Onizle(HttpClient c, EkstreBelgeDto d, params EkstreSatirYaz[] satirlar) =>
        c.PostAsJsonAsync($"/api/ekstre-aktar/{d.Id}/onizleme", new EkstreKaydetYaz(Guid.NewGuid(), d.Surum, satirlar), Ct);

    private static async Task<(EkstreKaydetYaz Istek, EkstreOnizlemeDto Onizleme)> OnizleOk(HttpClient c, EkstreBelgeDto d, params EkstreSatirYaz[] satirlar)
    {
        var istek = new EkstreKaydetYaz(Guid.NewGuid(), d.Surum, satirlar);
        var r = await c.PostAsJsonAsync($"/api/ekstre-aktar/{d.Id}/onizleme", istek, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        var onizleme = (await r.Content.ReadFromJsonAsync<EkstreOnizlemeDto>(Ct))!;
        return (istek with { OnizlemeOzeti = onizleme.OnizlemeOzeti, TekrarOnay = true }, onizleme);
    }

    private static Task<HttpResponseMessage> Kaydet(HttpClient c, EkstreBelgeDto d, EkstreKaydetYaz istek) =>
        c.PostAsJsonAsync($"/api/ekstre-aktar/{d.Id}/kaydet", istek, Ct);

    private static async Task<EkstreBelgeDto> KaydetOk(HttpClient c, EkstreBelgeDto d, EkstreKaydetYaz istek)
    {
        var r = await Kaydet(c, d, istek);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<EkstreBelgeDto>(Ct))!;
    }

    private static async Task<string> Hata(HttpResponseMessage r, HttpStatusCode durum)
    {
        Assert.Equal(durum, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hata").GetString()!;
    }

    private static async Task<int> KayitSayisi(HttpClient c, EkstreBelgeDto d) =>
        (await c.GetFromJsonAsync<EkstreBelgeDto>($"/api/ekstre-aktar/{d.Id}", Ct))!.Kayitlar.Count;

    [Fact]
    public async Task Web_pos_orani_komisyonu_ayin_web_pos_tutarlarina_gore_boler()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var (a, b) = (await Kanallar(c)) is [var x, var y, ..] ? (x, y) : throw new InvalidOperationException();
        await WebPos(c, Aralik, a.Ad, 1_500_000m);
        await WebPos(c, Aralik, b.Ad, 500_000m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 100m));

        var (istek, onizleme) = await OnizleOk(c, belge, Satir(1, Bugun, 100m));
        Assert.Equal([new TakipKanalPayi(a.Id, a.Ad, 75m), new TakipKanalPayi(b.Id, b.Ad, 25m)], onizleme.Satirlar.Single().Dagilimlar);

        var kayit = (await KaydetOk(c, belge, istek)).Kayitlar.Single();
        Assert.Equal(DagilimBicimleri.WebPosOrani, kayit.DagilimTuru);
        Assert.Equal([new TakipKanalPayi(a.Id, a.Ad, 75m), new TakipKanalPayi(b.Id, b.Ad, 25m)], kayit.Dagilimlar);
    }

    [Fact]
    public async Task Esit_web_pos_tutarinda_kalan_kurus_kucuk_kimlikli_kanala_gider()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        var (a, b) = (kanallar[0], kanallar[1]);
        await WebPos(c, Aralik, a.Ad, 1_000_000m);
        await WebPos(c, Aralik, b.Ad, 1_000_000m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 1000.01m));

        var (istek, _) = await OnizleOk(c, belge, Satir(1, Bugun, 1000.01m));
        var kayit = (await KaydetOk(c, belge, istek)).Kayitlar.Single();
        Assert.Equal([new TakipKanalPayi(a.Id, a.Ad, 500.01m), new TakipKanalPayi(b.Id, b.Ad, 500m)], kayit.Dagilimlar);
    }

    [Fact]
    public async Task Ayda_web_pos_tutari_yoksa_satir_kaydedilmez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var a = (await Kanallar(c))[0];
        await WebPos(c, Kasim, a.Ad, 1_000_000m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 100m));

        var hata = await Hata(await Onizle(c, belge, Satir(1, Bugun, 100m)), HttpStatusCode.BadRequest);
        Assert.Equal("Satır 1: Aralık 2026 için web POS tutarı girilmemiş. Önce o ayın haftalık kanal gelirlerine web POS tutarını girin.", hata);
        Assert.Equal(0, await KayitSayisi(c, belge));
    }

    [Fact]
    public async Task Ayin_ilk_gunundeki_satir_onceki_ayin_donemini_kullanmaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        var (a, b) = (kanallar[0], kanallar[1]);
        await WebPos(c, Kasim, a.Ad, 1_000_000m);
        await WebPos(c, Kasim30, a.Ad, 1_000_000m);
        await WebPos(c, Aralik, b.Ad, 1_000_000m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 100m));

        var (istek, _) = await OnizleOk(c, belge, Satir(1, Bugun, 100m));
        var kayit = (await KaydetOk(c, belge, istek)).Kayitlar.Single();
        Assert.Equal([new TakipKanalPayi(b.Id, b.Ad, 100m)], kayit.Dagilimlar);
    }

    [Fact]
    public async Task Web_pos_orani_kasa_ve_kanal_bakiyesine_ozel_dagilimla_ayni_etki_eder_ve_tekrar_uygulanmaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        var (a, b) = (kanallar[0], kanallar[1]);
        await WebPos(c, Aralik, a.Ad, 1_500m);
        await WebPos(c, Aralik, b.Ad, 500m);
        var once = (await c.GetFromJsonAsync<PanelDto>("/api/rapor/panel", Ct))!;
        var belge = await Belge(f, c, EkstreKaynaklari.Banka,
            Okunan(1, Bugun, 100m), Okunan(2, Bugun, 40m, yon: "Giris", tur: EkstreIslemTurleri.Gelir));

        var (istek, _) = await OnizleOk(c, belge, Satir(1, Bugun, 100m), Satir(2, Bugun, 40m, EkstreIslemTurleri.Gelir));
        await KaydetOk(c, belge, istek);

        async Task Dogrula()
        {
            var sonra = (await c.GetFromJsonAsync<PanelDto>("/api/rapor/panel", Ct))!;
            decimal Fark(int id) => sonra.Kanallar.Single(k => k.KanalId == id).Bakiye - once.Kanallar.Single(k => k.KanalId == id).Bakiye;
            Assert.Equal(-75m + 30m, Fark(a.Id));
            Assert.Equal(-25m + 10m, Fark(b.Id));
            Assert.Equal(-100m + 40m, sonra.GuncelKasa - once.GuncelKasa);
        }
        await Dogrula();

        // Aynı istek (aynı IstekId) yeniden gönderilirse etkisi ikinci kez uygulanmaz.
        await KaydetOk(c, belge, istek);
        await Dogrula();
        Assert.Equal(2, await KayitSayisi(c, belge));
    }

    private sealed class SayacliFabrika : KasaWebFactory
    {
        public KartHesapMaliyetiTests.SorguSayaci Sayac { get; } = new();
        public SayacliFabrika() => Saat = new SabitSaat(Bugun);
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(s => s.ConfigureDbContext<KasaDbContext>(o => o.AddInterceptors(Sayac)));
        }
    }

    /// <summary>Ayın web POS özeti satırların tutar sorgusu: yalnız bu üç sütunu seçer (varlığın tamamını okuyan sorgular farklıdır).</summary>
    private static int OzetSorgulari(KartHesapMaliyetiTests.SorguSayaci sayac) =>
        sayac.Komutlar.Count(k => k.Contains("\"WebPosTutarTl\"") && k.Contains("\"DonemStart\"") && k.Contains("\"KanalId\"") && !k.Contains("\"Surum\""));

    [Fact]
    public async Task Ayin_web_pos_ozeti_istek_basina_ay_basina_bir_kez_hesaplanir_sonuc_ayni_kalir()
    {
        await using var f = new SayacliFabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        var (a, b) = (kanallar[0], kanallar[1]);
        await WebPos(c, Aralik, a.Ad, 1_500m);
        await WebPos(c, Aralik, b.Ad, 500m);
        await WebPos(c, Kasim30, a.Ad, 100m);
        await WebPos(c, Kasim30, b.Ad, 300m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka,
            Okunan(1, Bugun, 100m), Okunan(2, Bugun, 40m, yon: "Giris", tur: EkstreIslemTurleri.Gelir),
            Okunan(3, Kasim30, 20m), Okunan(4, Bugun, 60m));

        f.Sayac.Sifirla();
        f.Sayac.Etkin = true;
        var (istek, onizleme) = await OnizleOk(c, belge, Satir(1, Bugun, 100m), Satir(2, Bugun, 40m, EkstreIslemTurleri.Gelir), Satir(3, Kasim30, 20m), Satir(4, Bugun, 60m));
        f.Sayac.Etkin = false;
        // Dört satır, iki ay: doğrulama ve önizleme aynı ayı yeniden hesaplamaz.
        Assert.Equal(2, OzetSorgulari(f.Sayac));
        Assert.Equal(
            [[new(a.Id, a.Ad, 75m), new(b.Id, b.Ad, 25m)], [new(a.Id, a.Ad, 30m), new(b.Id, b.Ad, 10m)], [new(a.Id, a.Ad, 5m), new(b.Id, b.Ad, 15m)], [new(a.Id, a.Ad, 45m), new(b.Id, b.Ad, 15m)]],
            onizleme.Satirlar.OrderBy(x => x.SatirNo).Select(x => x.Dagilimlar.ToArray()).ToArray());

        f.Sayac.Sifirla();
        f.Sayac.Etkin = true;
        var kayitlar = (await KaydetOk(c, belge, istek)).Kayitlar.Where(k => !k.Iptal).OrderBy(k => k.SatirNo).ToList();
        f.Sayac.Etkin = false;
        Assert.Equal(2, OzetSorgulari(f.Sayac));
        Assert.Equal(
            [[new(a.Id, a.Ad, 75m), new(b.Id, b.Ad, 25m)], [new(a.Id, a.Ad, 30m), new(b.Id, b.Ad, 10m)], [new(a.Id, a.Ad, 5m), new(b.Id, b.Ad, 15m)], [new(a.Id, a.Ad, 45m), new(b.Id, b.Ad, 15m)]],
            kayitlar.Select(k => k.Dagilimlar.ToArray()).ToArray());
    }

    [Fact]
    public async Task Tutar_web_pos_toplamini_asarsa_reddedilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        await WebPos(c, Aralik, kanallar[0].Ad, 60m);
        await WebPos(c, Aralik, kanallar[1].Ad, 40m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 150m));

        var hata = await Hata(await Onizle(c, belge, Satir(1, Bugun, 150m)), HttpStatusCode.BadRequest);
        Assert.Equal("Satır 1: Tutar, Aralık 2026 web POS toplamından (100,00 ₺) büyük; web POS tutarlarını kontrol edin.", hata);
    }

    [Fact]
    public async Task Web_pos_oraninda_kanal_ya_da_tutar_gonderilirse_reddedilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var a = (await Kanallar(c))[0];
        await WebPos(c, Aralik, a.Ad, 1_000m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 100m));

        var hata = await Hata(await Onizle(c, belge, Satir(1, Bugun, 100m, dagilim: [new KanalPayYaz(a.Id, 0m)])), HttpStatusCode.BadRequest);
        Assert.Equal("Satır 1: Web POS oranında kanal ve tutar sunucuda hesaplanır.", hata);
    }

    [Fact]
    public async Task Web_pos_orani_yalniz_banka_gelir_giderinde_kullanilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var a = (await Kanallar(c))[0];
        await WebPos(c, Aralik, a.Ad, 1_000m);

        const string Ileti = "Satır 1: Web POS oranı yalnız banka gelir/giderinde kullanılır.";
        var kart = await Belge(f, c, EkstreKaynaklari.Kart, Okunan(1, Bugun, 100m, tur: EkstreIslemTurleri.KartHarcama));
        Assert.Equal(Ileti, await Hata(await Onizle(c, kart, Satir(1, Bugun, 100m, EkstreIslemTurleri.KartHarcama)), HttpStatusCode.BadRequest));

        var erp = await Belge(f, c, EkstreKaynaklari.Erp, Okunan(1, Bugun, 100m));
        Assert.Equal(Ileti, await Hata(await Onizle(c, erp, Satir(1, Bugun, 100m)), HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Pasif_kanalin_web_pos_tutari_da_orana_katilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        var (a, b) = (kanallar[0], kanallar[1]);
        await WebPos(c, Aralik, a.Ad, 1_000m);
        await WebPos(c, Aralik, b.Ad, 1_000m);
        (await c.PutAsJsonAsync($"/api/kanallar/{b.Id}", new KanalYazDto(b.Ad, false), Ct)).EnsureSuccessStatusCode();
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 100m));

        var (istek, _) = await OnizleOk(c, belge, Satir(1, Bugun, 100m));
        var kayit = (await KaydetOk(c, belge, istek)).Kayitlar.Single();
        Assert.Equal([new TakipKanalPayi(a.Id, a.Ad, 50m), new TakipKanalPayi(b.Id, b.Ad, 50m)], kayit.Dagilimlar);
    }

    [Fact]
    public async Task Onizlemeden_sonra_web_pos_degisirse_kayit_yeniden_onizleme_ister()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = await Kanallar(c);
        var (a, b) = (kanallar[0], kanallar[1]);
        await WebPos(c, Aralik, a.Ad, 1_000m);
        await WebPos(c, Aralik, b.Ad, 1_000m);
        var belge = await Belge(f, c, EkstreKaynaklari.Banka, Okunan(1, Bugun, 100m));

        var (istek, _) = await OnizleOk(c, belge, Satir(1, Bugun, 100m));
        await WebPos(c, Aralik, b.Ad, 3_000m);

        var hata = await Hata(await Kaydet(c, belge, istek), HttpStatusCode.Conflict);
        Assert.Equal("Bilgiler değişmiş. Yeniden önizleyip onaylayın.", hata);
        Assert.Equal(0, await KayitSayisi(c, belge));
    }
}
