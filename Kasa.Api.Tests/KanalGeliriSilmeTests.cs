using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Kanal geliri silme (docs/specs/2026-11-30-kanal-geliri-silme.md): yanlış girilen dönem geliri gerekçeyle silinir, kasa ve kanal
/// etkisi kalkar, denetim kaydında iz kalır. Kilitli dönemdeki gelir ve hesap hareketine bağlı gelir silinmez; eski yinelenen grup
/// yalnız bütün satırlarıyla birlikte silinir; sürüm ve istek kimliği korunur; izleyici silemez. Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026.
/// </summary>
public class KanalGeliriSilmeTests
{
    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, GelenSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"/api/gelenler/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    private static async Task<(int Id, int Surum)> Gelir(HttpClient c, DateOnly donem, string kanal = "MEZAT", decimal tutar = 5_000m)
    {
        var r = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = donem, kanal, tutarTl = tutar, surum = 0 }, TestContext.Current.CancellationToken);
        var govde = await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode}: {govde}");
        var kok = JsonDocument.Parse(govde).RootElement;
        return (kok.GetProperty("id").GetInt32(), kok.GetProperty("surum").GetInt32());
    }

    private static async Task<int> Gelirler(HttpClient c, DateOnly donem) =>
        (await c.GetFromJsonAsync<JsonElement>($"/api/gelenler?donemStart={donem:yyyy-MM-dd}", TestContext.Current.CancellationToken)).GetArrayLength();

    [Fact]
    public async Task Silinen_gelirin_kasa_ve_kanal_etkisi_kalkar_denetimde_iz_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var (id, surum) = await Gelir(c, Month);
        Assert.Equal(once.GuncelKasa + 5_000m, (await Panel(c)).GuncelKasa);

        var (durum, govde) = await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum, "Yanlış kanala girildi"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        var sonra = await Panel(c);
        Assert.Equal(once.GuncelKasa, sonra.GuncelKasa);
        Assert.Equal(once.Kanallar.Select(k => (k.Kanal, k.Bakiye)), sonra.Kanallar.Select(k => (k.Kanal, k.Bakiye)));
        Assert.Equal(0, await Gelirler(c, Month));
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var iz = Assert.Single(db.DenetimOlaylari.Where(o => o.Tur == "Sil" && o.Varlik == "Gelen" && o.VarlikId == id.ToString()));
        Assert.Equal("Yanlış kanala girildi", iz.Gerekce);
    }

    /// <summary>Başka oturum geliri sildiyse, satırı gördüğü sürümle kaydeden eski form geliri yeniden oluşturmaz (409); satır olmadığını
    /// bilen kayıt (sürüm 0) yeni gelir girer.</summary>
    [Fact]
    public async Task Silinen_geliri_eski_surumle_kaydeden_form_yeniden_olusturmaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kasa = (await Panel(c)).GuncelKasa;
        var (id, surum) = await Gelir(c, Month);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum, "Yanlış giriş"))).Durum);

        var r = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = Month, kanal = "MEZAT", tutarTl = 7_000m, surum }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("Bu dönem ve kanalın geliri başka bir oturumda değişti. Güncel toplamı yükleyip tekrar deneyin.", Hata(await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(0, await Gelirler(c, Month));
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);

        await Gelir(c, Month, tutar: 7_000m);
        Assert.Equal(kasa + 7_000m, (await Panel(c)).GuncelKasa);
    }

    /// <summary>Silinip yeniden girilen gelirin sürümü yine 1'den başlar; eski formu açık kalan istemci gördüğü satırın kimliğini gönderdiği
    /// için yeni satırın üzerine yazamaz (409). Kimlik göndermeyen eski istemci önceki gibi yalnız sürümle denetlenir.</summary>
    [Fact]
    public async Task Silinip_yeniden_girilen_gelirin_ustune_eski_form_yazamaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var (eskiId, eskiSurum) = await Gelir(c, Month, tutar: 5_000m);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, eskiId, new GelenSilYaz(Guid.NewGuid(), eskiSurum, "Yanlış giriş"))).Durum);
        var (yeniId, yeniSurum) = await Gelir(c, Month, tutar: 6_000m);
        Assert.Equal(eskiSurum, yeniSurum);
        Assert.NotEqual(eskiId, yeniId);
        var kasa = (await Panel(c)).GuncelKasa;

        var r = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = Month, kanal = "MEZAT", tutarTl = 9_000m, surum = eskiSurum, id = eskiId },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);

        r = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = Month, kanal = "MEZAT", tutarTl = 9_000m, surum = yeniSurum, id = yeniId },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(kasa + 3_000m, (await Panel(c)).GuncelKasa);
    }

    [Fact]
    public async Task Ayni_istek_204_farkli_icerik_409_eski_surum_409_yok_404_gerekcesiz_400()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var (id, surum) = await Gelir(c, Month);
        var (durum, govde) = await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum + 3, "Eski sürüm"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Bu dönem ve kanalın geliri başka bir oturumda değişti. Güncel toplamı yükleyip tekrar deneyin.", Hata(govde));
        Assert.Equal(HttpStatusCode.BadRequest, (await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum, " "))).Durum);

        var istek = new GelenSilYaz(Guid.NewGuid(), surum, "Yanlış giriş");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, id, istek)).Durum);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, id, istek)).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(c, id, istek with { Aciklama = "Başka" })).Durum);
        (durum, govde) = await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum, "Yine"));
        Assert.Equal(HttpStatusCode.NotFound, durum);
        Assert.Equal("Gelir kaydı bulunamadı.", Hata(govde));
    }

    [Fact]
    public async Task Kilitli_donemdeki_gelir_silinemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var agustos = Month.AddMonths(-1);
        var (id, surum) = await Gelir(c, agustos);
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        await Post<AyKilidiDto>(c, "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, agustos.Year, agustos.Month, "Ay tamamlandı"));

        var (durum, govde) = await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.StartsWith($"{agustos.AddMonths(1).AddDays(-1):yyyy-MM-dd} tarihine kadar dönem kilitli.", Hata(govde), StringComparison.Ordinal);
        Assert.Equal(1, await Gelirler(c, agustos));
    }

    private static readonly DateOnly EskiDonem = new(2026, 9, 1);

    private static int EskiSurum(EskiGelirTests.EskiGelirFabrikasi f, int id)
    {
        using var db = f.Context();
        return db.Gelenler.Single(g => g.Id == id).Surum;
    }

    /// <summary>Eski sürümden kalan aynı dönem ve kanaldaki yinelenen satırlar (eski grup) düzenlenemez ama gerekçeyle bütün olarak
    /// silinebilir (sahip kararı, 30 Kasım 2026): istemci gördüğü grubun bütün satır kimliklerini gönderir; grup kasadan kalkar, her
    /// satırın denetim izi kalır, dönem ve kanal normal gelir girişine açılır. Aynı istek tekrarlanırsa yine 204 döner.</summary>
    [Fact]
    public async Task Eski_yinelenen_grup_gerekceyle_butun_olarak_silinir_donem_normal_girise_acilir()
    {
        await using var f = new EskiGelirTests.EskiGelirFabrikasi();
        using var c = await f.EditorClientAsync();
        var istek = new GelenSilYaz(Guid.NewGuid(), EskiSurum(f, 12), "Yinelenen kayıt", [14, 12]);

        var (durum, govde) = await Sil(c, 12, istek);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, 12, istek)).Durum);

        Assert.Equal(0, await Gelirler(c, EskiDonem));
        using (var db = f.Context())
        {
            var izler = db.DenetimOlaylari.Where(o => o.Tur == "Sil" && o.Varlik == "Gelen").OrderBy(o => o.VarlikId).ToList();
            Assert.Equal(new[] { "12", "14" }, izler.Select(o => o.VarlikId).ToArray());
            Assert.All(izler, o => Assert.Equal("Yinelenen kayıt", o.Gerekce));
            Assert.Equal(new[] { 16 }, db.Gelenler.Select(g => g.Id).ToArray());
        }
        var yeni = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = EskiDonem, kanal = "MEZAT", tutarTl = 79.90m, surum = 0 },
            TestContext.Current.CancellationToken);
        Assert.True(yeni.IsSuccessStatusCode, await yeni.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await Gelirler(c, EskiDonem));
    }

    /// <summary>Gönderilen kimlikler sunucudaki eski grupla birebir aynı değilse (eksik, fazla ya da hiç gönderilmemiş) hiçbir satır
    /// silinmez; satırlarından biri hesap hareketine bağlı eski grup da silinmez.</summary>
    [Fact]
    public async Task Eski_grup_kimlikleri_uyusmazsa_ya_da_hesaba_bagliysa_silinmez()
    {
        await using var f = new EskiGelirTests.EskiGelirFabrikasi();
        using var c = await f.EditorClientAsync();
        var surum = EskiSurum(f, 12);
        foreach (var grup in new int[]?[] { null, [12], [12, 14, 16] })
        {
            var (durum, govde) = await Sil(c, 12, new GelenSilYaz(Guid.NewGuid(), surum, "Yinelenen kayıt", grup));
            Assert.Equal(HttpStatusCode.Conflict, durum);
            Assert.Equal("Bu dönem ve kanalın eski gelir kayıtları değişmiş. Listeyi yenileyip tekrar deneyin.", Hata(govde));
        }
        using (var db = f.Context())
        {
            var hesap = new HesapEntity { Ad = "Banka", Tur = "Banka", AcilisTarihi = EskiDonem };
            db.Hesaplar.Add(hesap);
            db.SaveChanges();
            db.HesapHareketler.Add(new HesapHareketEntity { HesapId = hesap.Id, GelenId = 14, Tarih = EskiDonem, Tutar = -20.20m, Aciklama = "Gelir" });
            db.SaveChanges();
        }
        var (bagliDurum, bagliGovde) = await Sil(c, 12, new GelenSilYaz(Guid.NewGuid(), surum, "Yinelenen kayıt", [12, 14]));
        Assert.Equal(HttpStatusCode.Conflict, bagliDurum);
        Assert.Equal("Hesap hareketine bağlı gelir buradan silinemez.", Hata(bagliGovde));
        Assert.Equal(2, await Gelirler(c, EskiDonem));
    }

    [Fact]
    public async Task Hesap_hareketine_bagli_gelir_silinmez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var (id, surum) = await Gelir(c, Month);
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            var hesap = new HesapEntity { Ad = "Banka", Tur = "Banka", AcilisTarihi = Month };
            db.Hesaplar.Add(hesap);
            db.SaveChanges();
            db.HesapHareketler.Add(new HesapHareketEntity { HesapId = hesap.Id, GelenId = id, Tarih = Month, Tutar = 5_000m, Aciklama = "Gelir" });
            db.SaveChanges();
        }
        var (durum, govde) = await Sil(c, id, new GelenSilYaz(Guid.NewGuid(), surum, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Hesap hareketine bağlı gelir buradan silinemez.", Hata(govde));
        Assert.Equal(1, await Gelirler(c, Month));
    }

    [Fact]
    public async Task Izleyici_geliri_silemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var (id, surum) = await Gelir(c, Month);
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-gelir-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-gelir-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, id, new GelenSilYaz(Guid.NewGuid(), surum, "Deneme"))).Durum);
        Assert.Equal(1, await Gelirler(c, Month));
    }
}
