using System.Net;
using System.Text.Json;

namespace Kasa.ApiClient.Tests;

public class AylikGiderApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static KasaApiClient Client(SahteHandler h) => new(new HttpClient(h) { BaseAddress = new("https://ornek.test/") }, new BellekTokenStore());

    /// <summary>Şablon silme (docs/specs/2026-11-30-aylik-gider-sablonu-silme.md): DELETE gövdesinde istek kimliği, sürüm ve gerekçe
    /// gider; yanıt 204.</summary>
    [Fact]
    public async Task Sablon_silme_DELETE_govdesinde_surum_ve_gerekce_gonderir()
    {
        var h = new SahteHandler().Kuyrukla(HttpStatusCode.NoContent);
        var g = new AylikGiderSablonSilYaz(Guid.NewGuid(), 3, "Yanlış şablon girildi");
        await Client(h).AylikGiderSablonSilAsync(12, g);
        Assert.Equal((HttpMethod.Delete, "/api/aylik-giderler/sablonlar/12"), (h.SonIstek!.Method, h.SonIstek.RequestUri!.AbsolutePath));
        Assert.Equal(g, JsonSerializer.Deserialize<AylikGiderSablonSilYaz>(h.SonGovde!, Json));
    }

    /// <summary>Kaydedilmiş ödemesi olan şablonun 409'u okunur iletiyle istisnaya çevrilir.</summary>
    [Fact]
    public async Task Sablon_silme_409_iletisini_okur()
    {
        const string ileti = "Bu şablonun kaydedilmiş ödemeleri var: 09.2026. Şablonu silmeden önce bu ödemeleri \"Ödemeyi iptal et\" ile iptal edin.";
        var h = new SahteHandler().Kuyrukla(HttpStatusCode.Conflict, JsonSerializer.Serialize(new { hata = ileti }));
        var hata = await Assert.ThrowsAsync<KasaApiException>(() => Client(h).AylikGiderSablonSilAsync(12, new AylikGiderSablonSilYaz(Guid.NewGuid(), 1, "Yanlış")));
        Assert.Equal((HttpStatusCode.Conflict, ileti), (hata.DurumKodu, hata.Message));
    }
}
