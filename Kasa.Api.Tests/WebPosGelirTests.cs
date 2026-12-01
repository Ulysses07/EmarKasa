using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Kasa.Api.Tests;

/// <summary>
/// Haftalık gelirin web POS kısmı ve web POS ay okuma ucu (docs/specs/2026-12-01-webpos-komisyon-orani.md). Sunucu saati 1 Aralık 2026,
/// takip başlangıcı 1 Kasım 2026: Kasım dönemleri 1, 2–8, 9–15, 16–22, 23–29, 30.
/// </summary>
public class WebPosGelirTests
{
    private static readonly DateOnly Bugun = new(2026, 12, 1);
    private static readonly DateOnly Donem = new(2026, 11, 2);

    private static KasaWebFactory Fabrika() => KasaWebFactory.Sabit(Bugun);

    private static async Task<HttpClient> Editor(KasaWebFactory f)
    {
        var c = await f.EditorClientAsync();
        (await c.PutAsJsonAsync("/api/ayarlar", new { takipBaslangic = new DateOnly(2026, 11, 1), kasaAcilisDevri = 0m }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        return c;
    }

    private static Task<HttpResponseMessage> Yaz(HttpClient c, object govde) =>
        c.PutAsJsonAsync("/api/gelenler", govde, TestContext.Current.CancellationToken);

    private static object Gelir(DateOnly donem, string kanal, decimal tutar, decimal? webPos = null, int? surum = null) =>
        webPos is null ? new { donemStart = donem, kanal, tutarTl = tutar, surum } : new { donemStart = donem, kanal, tutarTl = tutar, webPosTutarTl = webPos, surum };

    private static async Task<JsonElement> Govde(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;

    private static async Task<decimal> WebPos(HttpClient c, DateOnly donem, string kanal)
    {
        var liste = await c.GetFromJsonAsync<JsonElement>($"/api/gelenler?donemStart={donem:yyyy-MM-dd}", TestContext.Current.CancellationToken);
        return liste.EnumerateArray().Single(g => g.GetProperty("kanal").GetString() == kanal).GetProperty("webPosTutarTl").GetDecimal();
    }

    private static async Task<int> SurumDe(HttpClient c, DateOnly donem, string kanal)
    {
        var liste = await c.GetFromJsonAsync<JsonElement>($"/api/gelenler?donemStart={donem:yyyy-MM-dd}", TestContext.Current.CancellationToken);
        return liste.EnumerateArray().Single(g => g.GetProperty("kanal").GetString() == kanal).GetProperty("surum").GetInt32();
    }

    private static async Task HataBekle(HttpResponseMessage r, string alan, string ileti)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var hatalar = (await Govde(r)).GetProperty("errors");
        Assert.Equal(ileti, hatalar.GetProperty(alan)[0].GetString());
    }

    [Fact]
    public async Task Web_pos_tutari_gelirle_kaydedilir_ve_okunur()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var r = await Yaz(c, Gelir(Donem, "MEZAT", 1_200_000m, 1_000_000m));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1_000_000m, (await Govde(r)).GetProperty("webPosTutarTl").GetDecimal());
        Assert.Equal(1_000_000m, await WebPos(c, Donem, "MEZAT"));
    }

    [Fact]
    public async Task Web_pos_tutari_donem_gelirini_asamaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        await HataBekle(await Yaz(c, Gelir(Donem, "MEZAT", 1000m, 1000.01m)), "webPosTutarTl", "Web POS kısmı dönem gelirini aşamaz.");
        Assert.Equal(0, (await c.GetFromJsonAsync<JsonElement>("/api/gelenler", TestContext.Current.CancellationToken)).GetArrayLength());
    }

    [Fact]
    public async Task Negatif_web_pos_tutari_reddedilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var r = await Yaz(c, Gelir(Donem, "MEZAT", 1000m, -1m));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Govde(r)).GetProperty("errors").TryGetProperty("webPosTutarTl", out _));
    }

    [Fact]
    public async Task Kurus_hassasiyetinden_fazla_web_pos_tutari_reddedilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var r = await Yaz(c, Gelir(Donem, "MEZAT", 1000m, 10.005m));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Govde(r)).GetProperty("errors").TryGetProperty("webPosTutarTl", out _));
    }

    [Fact]
    public async Task Eksi_donem_gelirinde_web_pos_sifirdan_buyuk_olamaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        await HataBekle(await Yaz(c, Gelir(Donem, "MEZAT", -500m, 1m)), "webPosTutarTl", "Web POS kısmı dönem gelirini aşamaz.");
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", -500m, 0m))).StatusCode);
    }

    [Fact]
    public async Task Alan_gondermeyen_eski_istemci_web_pos_tutarini_korur_ve_toplama_indirir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1_200_000m, 1_000_000m))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1_300_000m))).StatusCode);
        Assert.Equal(1_000_000m, await WebPos(c, Donem, "MEZAT"));

        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 800_000m))).StatusCode);
        Assert.Equal(800_000m, await WebPos(c, Donem, "MEZAT"));

        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem.AddDays(7), "MEZAT", 500m))).StatusCode);
        Assert.Equal(0m, await WebPos(c, Donem.AddDays(7), "MEZAT"));
    }

    [Fact]
    public async Task Web_pos_tutari_acikca_sifirlanabilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1000m, 600m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1000m, 0m))).StatusCode);
        Assert.Equal(0m, await WebPos(c, Donem, "MEZAT"));
    }

    [Fact]
    public async Task Hesaba_bagli_gelirin_web_pos_tutari_degistirilemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var id = (await Govde(await Yaz(c, Gelir(Donem, "MEZAT", 5_000m, 1_000m)))).GetProperty("id").GetInt32();
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            var hesap = new HesapEntity { Ad = "Banka", Tur = "Banka", AcilisTarihi = Donem };
            db.Hesaplar.Add(hesap);
            db.SaveChanges();
            db.HesapHareketler.Add(new HesapHareketEntity { HesapId = hesap.Id, GelenId = id, Tarih = Donem, Tutar = 5_000m, Aciklama = "Gelir" });
            db.SaveChanges();
        }
        var r = await Yaz(c, Gelir(Donem, "MEZAT", 5_000m, 2_000m));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("Hesaba bağlı gelirin web POS kısmı buradan değiştirilemez.", (await Govde(r)).GetProperty("hata").GetString());
        Assert.Equal(1_000m, await WebPos(c, Donem, "MEZAT"));
        // Aynı değerle kayıt ve alan göndermeyen eski istemci hesaba bağlı geliri bozmaz.
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 5_000m, 1_000m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 5_000m))).StatusCode);
    }

    [Fact]
    public async Task Kilitli_aydaki_gelirin_web_pos_tutari_degistirilemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1_000m, 100m))).StatusCode);
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        (await c.PostAsJsonAsync("/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, 2026, 11, "Ay tamamlandı"), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var tutarDegisikligi = await Yaz(c, Gelir(Donem, "MEZAT", 2_000m, 100m));
        var webPosDegisikligi = await Yaz(c, Gelir(Donem, "MEZAT", 1_000m, 200m));
        Assert.Equal(HttpStatusCode.Conflict, tutarDegisikligi.StatusCode);
        Assert.Equal(tutarDegisikligi.StatusCode, webPosDegisikligi.StatusCode);
        Assert.Equal(100m, await WebPos(c, Donem, "MEZAT"));
    }

    [Fact]
    public async Task Web_pos_degisikligi_denetim_izine_yazilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1_000m, 100m))).StatusCode);
        var surum = await SurumDe(c, Donem, "MEZAT");
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1_000m, 250m, surum))).StatusCode);

        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var olaylar = db.DenetimOlaylari.Where(o => o.Varlik == "Gelen").OrderBy(o => o.Id).ToList();
        Assert.Equal(2, olaylar.Count);
        var degisiklik = olaylar[1];
        Assert.Equal("Degistir", degisiklik.Tur);
        Assert.Contains("100", degisiklik.OncekiJson);
        Assert.Contains("\"WebPosTutarTl\":250", degisiklik.YeniJson);
        Assert.Contains("\"WebPosTutarTl\":100", olaylar[0].YeniJson);
    }

    [Fact]
    public async Task Web_pos_ayi_kanal_toplamlarini_ve_girilen_donem_sayisini_verir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kanallar = (await c.GetFromJsonAsync<JsonElement>("/api/kanallar", TestContext.Current.CancellationToken)).EnumerateArray()
            .Select(k => (Id: k.GetProperty("id").GetInt32(), Ad: k.GetProperty("ad").GetString()!)).OrderBy(k => k.Id).ToList();
        var (a, b) = (kanallar[0], kanallar[1]);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, a.Ad, 400_000m, 300_000m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, b.Ad, 400_000m, 100_000m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(new DateOnly(2026, 11, 9), a.Ad, 50_000m, 0m))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(new DateOnly(2026, 11, 9), b.Ad, 400_000m, 100_000m))).StatusCode);
        // Başka ayın web POS'u sayılmaz.
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(new DateOnly(2026, 12, 1), a.Ad, 9_000m, 9_000m))).StatusCode);

        var ay = (await c.GetFromJsonAsync<WebPosAyDto>("/api/gelenler/webpos?yil=2026&ay=11", TestContext.Current.CancellationToken))!;
        Assert.Equal(new WebPosAyDto(2026, 11, 500_000m, 2, 6,
            [new WebPosKanalDto(a.Id, a.Ad, 300_000m), new WebPosKanalDto(b.Id, b.Ad, 200_000m)]), ay with { Kanallar = ay.Kanallar.ToList() },
            new WebPosAyKarsilastirici());
    }

    [Fact]
    public async Task Eski_yinelenen_grup_satirlari_web_pos_ayina_sayilmaz()
    {
        await using var f = new EskiGelirTests.EskiGelirFabrikasi();
        using var c = await f.EditorClientAsync();
        // Tohum: 1 Eylül'de eski yinelenen grup (Id 12, 14), 7 Eylül'de normal satır (Id 16).
        using (var db = f.Context())
            db.Database.ExecuteSqlRaw("UPDATE Gelenler SET WebPosTutarTl = '10' WHERE Id IN (12, 16);");
        var ay = (await c.GetFromJsonAsync<WebPosAyDto>("/api/gelenler/webpos?yil=2026&ay=9", TestContext.Current.CancellationToken))!;
        Assert.Equal(10m, ay.Toplam);
        Assert.Equal(1, ay.GirilenDonem);
        var kanal = Assert.Single(ay.Kanallar);
        Assert.Equal(("MEZAT", 10m), (kanal.Kanal, kanal.WebPosTutarTl));
    }

    /// <summary>Girilen dönem payda ile aynı aralıktan sayılır (takip başlangıcı ile bugün arası): ileri tarihli dönem GirilenDonem'e girmez,
    /// ama Toplam ve Kanallar'da kalır (spec kural 1).</summary>
    [Fact]
    public async Task Ileri_tarihli_donemin_web_pos_tutari_girilen_donem_sayisina_girmez_toplama_girer()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var ileri = new DateOnly(2026, 12, 7); // bugün 1 Aralık 2026 (Salı): 1-6 Aralık süren dönem, 7 Aralık ileride
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(ileri, "MEZAT", 5_000m, 5_000m))).StatusCode);

        var ay = (await c.GetFromJsonAsync<WebPosAyDto>("/api/gelenler/webpos?yil=2026&ay=12", TestContext.Current.CancellationToken))!;
        Assert.Equal(5_000m, ay.Toplam);
        Assert.Equal("MEZAT", Assert.Single(ay.Kanallar).Kanal);
        Assert.Equal(1, ay.DonemSayisi);
        Assert.Equal(0, ay.GirilenDonem);

        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(new DateOnly(2026, 12, 1), "MEZAT", 1_000m, 1_000m))).StatusCode);
        ay = (await c.GetFromJsonAsync<WebPosAyDto>("/api/gelenler/webpos?yil=2026&ay=12", TestContext.Current.CancellationToken))!;
        Assert.Equal(6_000m, ay.Toplam);
        Assert.Equal(1, ay.GirilenDonem);
        Assert.True(ay.GirilenDonem <= ay.DonemSayisi);

        // Gelecek ay: aralık boş, payda 0, girilen 0.
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(new DateOnly(2027, 1, 4), "MEZAT", 700m, 700m))).StatusCode);
        var gelecek = (await c.GetFromJsonAsync<WebPosAyDto>("/api/gelenler/webpos?yil=2027&ay=1", TestContext.Current.CancellationToken))!;
        Assert.Equal((700m, 0, 0), (gelecek.Toplam, gelecek.GirilenDonem, gelecek.DonemSayisi));
    }

    [Fact]
    public async Task Pasif_kanalin_o_ayki_web_pos_tutari_ayda_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        Assert.Equal(HttpStatusCode.OK, (await Yaz(c, Gelir(Donem, "MEZAT", 1_000m, 1_000m))).StatusCode);
        (await c.PutAsJsonAsync("/api/kanallar/1", new KanalYazDto("MEZAT", false), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var ay = (await c.GetFromJsonAsync<WebPosAyDto>("/api/gelenler/webpos?yil=2026&ay=11", TestContext.Current.CancellationToken))!;
        Assert.Equal("MEZAT", Assert.Single(ay.Kanallar).Kanal);
    }

    [Fact]
    public async Task Web_pos_ayi_gecersiz_ay_icin_400()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/gelenler/webpos?yil=2026&ay=13", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/gelenler/webpos?yil=1999&ay=1", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/gelenler/webpos?yil=2026&ay=12", TestContext.Current.CancellationToken)).StatusCode);

        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-web-pos-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-web-pos-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await izleyici.GetAsync("/api/gelenler/webpos?yil=2026&ay=11", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public void Gelir_web_pos_gocu_mevcut_satirlari_sifirla_doldurur()
    {
        using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        connection.Open();
        using var db = new KasaDbContext(new DbContextOptionsBuilder<KasaDbContext>().UseSqlite(connection).Options);
        db.GetService<IMigrator>().Migrate(Kasa.Api.Migrations.EskiGelirGrubuSilme.Kimlik);
        using (var komut = connection.CreateCommand())
        {
            komut.CommandText = """
                INSERT INTO Kanallar (Id, Ad, Aktif, Sira, AcilisDevri, Surum) VALUES (1, 'MEZAT', 1, 0, '0', 0);
                INSERT INTO Gelenler (DonemStart, Kanal, KanalId, TutarTl, Surum) VALUES ('2026-09-01', 'MEZAT', 1, '42.75', 3);
                """;
            komut.ExecuteNonQuery();
        }

        KasaVeritabaniBaslatici.Baslat(db);

        Assert.Contains(Kasa.Api.Migrations.GelirWebPos.Kimlik, db.Database.GetAppliedMigrations());
        var gelir = Assert.Single(db.Gelenler);
        Assert.Equal(42.75m, gelir.TutarTl);
        Assert.Equal(0m, gelir.WebPosTutarTl);
        Assert.Equal(3, gelir.Surum);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    /// <summary>Kanal listesi değer olarak karşılaştırılır (record eşitliği listeyi başvuruyla karşılaştırır).</summary>
    private sealed class WebPosAyKarsilastirici : IEqualityComparer<WebPosAyDto>
    {
        public bool Equals(WebPosAyDto? x, WebPosAyDto? y) =>
            x is not null && y is not null && (x.Yil, x.Ay, x.Toplam, x.GirilenDonem, x.DonemSayisi) == (y.Yil, y.Ay, y.Toplam, y.GirilenDonem, y.DonemSayisi)
            && x.Kanallar.SequenceEqual(y.Kanallar);
        public int GetHashCode(WebPosAyDto o) => o.Toplam.GetHashCode();
    }
}
