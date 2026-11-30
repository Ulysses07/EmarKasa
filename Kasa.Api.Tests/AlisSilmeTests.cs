using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Alış silme (docs/specs/2026-11-30-alis-silme.md): yanlış girilen alış gerekçeyle silinir; alış, kalemleri, kanal dağılımları ve
/// belgeleri kalkar, denetim kaydında her satırın izi gerekçeyle kalır. Etkin ödemesi olan alış silinmez (önce ödeme iptal edilir);
/// ödemesi kilitli döneme düşen alışta ay kilidi iletisi döner. Sürüm ve istek kimliği korunur; alıcı ve izleyici silemez.
/// Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026, açılış kasası 1.000.
/// </summary>
public class AlisSilmeTests
{
    private const string Yol = "/api/alis";
    private static DateOnly Gecen => Month.AddMonths(-1);
    private static string GecenAyRaporu => $"/api/rapor/aylik?yil={Gecen.Year}&ay={Gecen.Month}";

    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, AlisSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"{Yol}/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    /// <summary>İki kalemli, iki kanallı alış (120 TL: MEZAT 80, PERAKENDE 40).</summary>
    private static Task<AlisDto> Alis(HttpClient c, string tedarikci = "Yanlış tedarikçi", DateOnly? tarih = null) =>
        Post<AlisDto>(c, Yol, new AlisYaz(0, tarih ?? Today, tedarikci, "Not", [new("Mal", 100m, [new(1, 60m), new(2, 40m)]), new("Nakliye", 20m, [new(1, 20m)])]));

    private static async Task<AlisDto> Onayla(HttpClient c, AlisDto a)
    {
        a = await Post<AlisDto>(c, $"{Yol}/{a.Id}/gonder", new AlisDurumYaz(a.Surum));
        return await Post<AlisDto>(c, $"{Yol}/{a.Id}/onayla", new AlisDurumYaz(a.Surum));
    }

    private static async Task<List<AlisDto>> Liste(HttpClient c) => (await c.GetFromJsonAsync<List<AlisDto>>(Yol, TestContext.Current.CancellationToken))!;

    private static async Task Kapat(HttpClient c, DateOnly ay)
    {
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        await Post<AyKilidiDto>(c, "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, ay.Year, ay.Month, "Ay tamamlandı"));
    }

    private static T Oku<T>(KasaWebFactory f, Func<KasaDbContext, T> sorgu)
    {
        using var kapsam = f.Services.CreateScope();
        return sorgu(kapsam.ServiceProvider.GetRequiredService<KasaDbContext>());
    }

    [Fact]
    public async Task Taslak_alis_gerekceyle_silinir_kalemleri_ve_dagilimlari_kalkar_denetimde_iz_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kalan = await Alis(c, "Doğru tedarikçi");
        var alis = await Alis(c);
        var kalemler = alis.Kalemler.Select(k => k.Id).ToList();

        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "  Yanlış tedarikçiye girildi  "));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        Assert.Equal([kalan.Id], (await Liste(c)).Select(a => a.Id));
        Assert.False(Oku(f, db => db.Alislar.Any(a => a.Id == alis.Id)));
        Assert.False(Oku(f, db => db.AlisKalemler.Any(k => k.AlisId == alis.Id)));
        Assert.False(Oku(f, db => db.AlisDagilimlar.Any(d => kalemler.Contains(d.AlisKalemId))));
        Assert.Equal(3, Oku(f, db => db.AlisDagilimlar.Count()));
        var anahtar = alis.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var iz = Oku(f, db => db.DenetimOlaylari.AsNoTracking().Where(o => o.Tur == "Sil" && o.Varlik == "Alis" && o.VarlikId == anahtar).ToList());
        Assert.Equal("Yanlış tedarikçiye girildi", Assert.Single(iz).Gerekce);
        Assert.Equal("Yanlış tedarikçi", JsonDocument.Parse(iz[0].OncekiJson!).RootElement.GetProperty("Tedarikci").GetString());
        Assert.Equal(2, Oku(f, db => db.DenetimOlaylari.Count(o => o.Tur == "Sil" && o.Varlik == "AlisKalem" && o.Gerekce == "Yanlış tedarikçiye girildi")));
        Assert.Equal(3, Oku(f, db => db.DenetimOlaylari.Count(o => o.Tur == "Sil" && o.Varlik == "AlisDagilim" && o.Gerekce == "Yanlış tedarikçiye girildi")));
    }

    [Fact]
    public async Task Onayli_ve_odemesiz_alis_silinir_kasa_degismez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var alis = await Onayla(c, await Alis(c));
        Assert.Equal("Onaylandi", alis.Durum);

        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"))).Durum);

        Assert.Empty(await Liste(c));
        var sonra = await Panel(c);
        Assert.Equal(once.GuncelKasa, sonra.GuncelKasa);
        Assert.Equal(once.Kanallar.Select(k => (k.Kanal, k.Bakiye)), sonra.Kanallar.Select(k => (k.Kanal, k.Bakiye)));
    }

    /// <summary>Kural: etkin ödemesi olan alış silinmez; ödeme iptali gideri ve kasa etkisini kaldırır, ardından alış silinir ve
    /// kasa, kanal bakiyeleri ve gider listesi alış hiç girilmemiş gibi olur.</summary>
    [Fact]
    public async Task Etkin_odemesi_olan_alis_silinmez_odeme_iptal_edilince_silinir_kasa_etkisi_kalkar()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var alis = await Onayla(c, await Alis(c));
        alis = await Post<AlisDto>(c, $"{Yol}/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Today, 60m));
        Assert.Equal(once.GuncelKasa - 60m, (await Panel(c)).GuncelKasa);

        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Alışın etkin ödemesi var. Silmeden önce ödemeleri iptal edin; iptal gideri ve kasa etkisini kaldırır.", Hata(govde));
        Assert.Single(await Liste(c));
        Assert.Equal(once.GuncelKasa - 60m, (await Panel(c)).GuncelKasa);

        var odeme = Assert.Single(alis.Odemeler);
        alis = await Post<AlisDto>(c, $"{Yol}/{alis.Id}/odemeler/{odeme.Id}/iptal", new AlisOdemeIptal(alis.Surum, Guid.NewGuid(), "Yanlış ödeme"));
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"))).Durum);

        var sonra = await Panel(c);
        Assert.Equal(once.GuncelKasa, sonra.GuncelKasa);
        Assert.Equal(once.Kanallar.Select(k => (k.Kanal, k.Bakiye)), sonra.Kanallar.Select(k => (k.Kanal, k.Bakiye)));
        Assert.Empty(await Liste(c));
        Assert.Empty((await c.GetFromJsonAsync<JsonElement>("/api/islemler", ct)).EnumerateArray());
        Assert.False(Oku(f, db => db.Islemler.Any(i => i.Id == odeme.IslemId)));
    }

    [Fact]
    public async Task Ayni_istek_tekrari_204_alir_farkli_icerikle_409_eski_surum_409_silinmis_alis_404()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var alis = await Alis(c);

        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum + 5, "Eski sürüm"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Alış başka bir işlemle değişti. Listeyi yenileyip tekrar deneyin.", Hata(govde));

        var istek = new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, alis.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, alis.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(c, alis.Id, istek with { Aciklama = "Başka" })).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(c, alis.Id, istek with { Surum = alis.Surum + 1 })).Durum);
        (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yine"));
        Assert.Equal(HttpStatusCode.NotFound, durum);
        Assert.Equal("Alış bulunamadı.", Hata(govde));
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("")]
    public async Task Gerekcesiz_silme_400_alis_kalir(string gerekce)
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var alis = await Alis(c);
        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, gerekce));
        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Equal("Silme nedenini yazın.", Hata(govde));
        Assert.Single(await Liste(c));
        (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, new string('a', 2001)));
        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Equal("Silme nedeni en fazla 2000 karakter olabilir.", Hata(govde));
        Assert.Single(await Liste(c));
    }

    /// <summary>Ödemesi kilitli döneme düşen alışta iptal de kilide takılır: kullanıcıya önce ödeme iptali değil, ay kilidi söylenir.
    /// Kilitli ayın raporu birebir aynı kalır.</summary>
    [Fact]
    public async Task Kilitli_aya_odemesi_dusen_alis_silinemez_kilitli_ay_degismez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var alis = await Onayla(c, await Alis(c, tarih: Gecen));
        alis = await Post<AlisDto>(c, $"{Yol}/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Gecen.AddDays(9), 50m));
        var rapor = await c.GetStringAsync(GecenAyRaporu, ct);
        var kasa = (await Panel(c)).GuncelKasa;
        await Kapat(c, Gecen);

        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.StartsWith($"{Gecen.AddMonths(1).AddDays(-1):yyyy-MM-dd} tarihine kadar dönem kilitli.", Hata(govde), StringComparison.Ordinal);
        Assert.Single(await Liste(c));
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);
        await KilitliAyRaporuDegismedi(f, c, rapor);
    }

    /// <summary>Ödemesiz alışın raporlara etkisi yoktur (kasa ve kanal sonuçları yalnız ödemelerden gelir): kilitli aya tarihli ama
    /// ödemesiz alış silinir, kilitli ayın raporu birebir aynı kalır (düzenleme kuralıyla aynı).</summary>
    [Fact]
    public async Task Kilitli_aya_tarihli_odemesiz_alis_silinir_kilitli_ay_degismez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var alis = await Onayla(c, await Alis(c, tarih: Gecen));
        var rapor = await c.GetStringAsync(GecenAyRaporu, TestContext.Current.CancellationToken);
        await Kapat(c, Gecen);

        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Empty(await Liste(c));
        await KilitliAyRaporuDegismedi(f, c, rapor);
    }

    /// <summary>Belge satırı alışa bağlıdır (alışsız belge tutulamaz): alış silinince belgeleri (kaldırılmışlar dahil) de silinir; her
    /// belgenin bütün alanları (dosya adı, içerik özeti, yükleyen, önceki kaldırma gerekçesi) denetim kaydında silme gerekçesiyle kalır.
    /// Başka alışın belgesi yerinde kalır.</summary>
    [Fact]
    public async Task Alisin_belgeleri_alisla_birlikte_silinir_izleri_denetimde_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kalan = await Alis(c, "Doğru tedarikçi");
        var alis = await Alis(c);
        async Task<BelgeDto> Yukle(int alisId, string ad)
        {
            using var r = await AlisTestYardimcisi.YukleYanit(c, alisId, AlisTestYardimcisi.Pdf(64), ad);
            Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync(ct));
            return (await r.Content.ReadFromJsonAsync<BelgeDto>(ct))!;
        }
        var fatura = await Yukle(alis.Id, "fatura.pdf");
        var kaldirilan = await Yukle(alis.Id, "mukerrer.pdf");
        var baskasinin = await Yukle(kalan.Id, "dogru-fatura.pdf");
        using (var istek = new HttpRequestMessage(HttpMethod.Delete, $"/api/belgeler/{kaldirilan.Id}") { Content = JsonContent.Create(new BelgeSilYaz("Mükerrer yükleme")) })
            Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(istek, ct)).StatusCode);

        var (durum, govde) = await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        Assert.Equal([baskasinin.Id], Oku(f, db => db.Belgeler.Select(b => b.Id).ToList()));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/belgeler/{fatura.Id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"{Yol}/{alis.Id}/belgeler", ct)).StatusCode);
        foreach (var (belge, oncekiGerekce) in new[] { (fatura, (string?)null), (kaldirilan, "Mükerrer yükleme") })
        {
            var anahtar = belge.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var olay = Assert.Single(Oku(f, db => db.DenetimOlaylari.AsNoTracking().Where(o => o.Tur == "Sil" && o.Varlik == "Belge" && o.VarlikId == anahtar).ToList()));
            Assert.Equal("Yanlış giriş", olay.Gerekce);
            var onceki = JsonDocument.Parse(olay.OncekiJson!).RootElement;
            Assert.Equal(belge.DosyaAdi, onceki.GetProperty("DosyaAdi").GetString());
            Assert.Equal(alis.Id, onceki.GetProperty("AlisId").GetInt32());
            Assert.False(string.IsNullOrEmpty(onceki.GetProperty("IcerikOzeti").GetString()));
            Assert.Equal(oncekiGerekce, onceki.GetProperty("SilmeGerekcesi").GetString());
        }
    }

    /// <summary>Silinen alışa ait eski ödeme isteklerinin tekrarı (yanıtı kaybolan iptal ya da ödeme) sunucu hatası vermez: ilk yanıt
    /// yeniden üretilemez, açık bir 409 döner.</summary>
    [Fact]
    public async Task Silinen_alisin_odeme_istekleri_tekrar_edilince_409_doner()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var alis = await Alis(c);
        var odemeIstegi = new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Today, 30m);
        alis = await Post<AlisDto>(c, $"{Yol}/{alis.Id}/odemeler", odemeIstegi);
        var odeme = Assert.Single(alis.Odemeler);
        var iptalIstegi = new AlisOdemeIptal(alis.Surum, Guid.NewGuid(), "Yanlış ödeme");
        alis = await Post<AlisDto>(c, $"{Yol}/{alis.Id}/odemeler/{odeme.Id}/iptal", iptalIstegi);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, alis.Id, new AlisSilYaz(Guid.NewGuid(), alis.Surum, "Yanlış giriş"))).Durum);

        foreach (var (yol, govde) in new (string, object)[] { ($"{Yol}/{alis.Id}/odemeler/{odeme.Id}/iptal", iptalIstegi), ($"{Yol}/{alis.Id}/odemeler", odemeIstegi) })
        {
            using var r = await c.PostAsJsonAsync(yol, govde, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
            Assert.Equal("Bu istekle değiştirilen alış silinmiş. Listeyi yenileyin.", Hata(await r.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));
        }
    }

    [Fact]
    public async Task Alici_ve_izleyici_alisi_silemez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        using var alici = await AlisTestYardimcisi.Alici(f, c, "silmeyen-alici");
        var taslak = await AlisTestYardimcisi.Taslak(alici, "Alıcının taslağı");
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(alici, taslak.Id, new AlisSilYaz(Guid.NewGuid(), taslak.Surum, "Deneme"))).Durum);

        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-alis-sifresi" }, ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-alis-sifresi" }, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, taslak.Id, new AlisSilYaz(Guid.NewGuid(), taslak.Surum, "Deneme"))).Durum);

        Assert.Equal([taslak.Id], (await Liste(c)).Select(a => a.Id));
    }

    /// <summary>Kilitli ayın dondurulmuş raporu ve canlı hesabı kapatma öncesi rapora birebir eşittir.</summary>
    private static async Task KilitliAyRaporuDegismedi(KasaWebFactory f, HttpClient c, string kilitOncesi)
    {
        var beklenen = JsonNode.Parse(kilitOncesi)!.AsObject();
        beklenen["kuralSurumu"] = HesapServisi.AcikAyKurali;
        beklenen["dondurulmus"] = true;
        Assert.Equal(beklenen.ToJsonString(), await c.GetStringAsync(GecenAyRaporu, TestContext.Current.CancellationToken));
        using var scope = f.Services.CreateScope();
        var canli = scope.ServiceProvider.GetRequiredService<HesapServisi>().Aylik(Gecen.Year, Gecen.Month);
        Assert.Equal(kilitOncesi, JsonSerializer.Serialize(canli, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}
