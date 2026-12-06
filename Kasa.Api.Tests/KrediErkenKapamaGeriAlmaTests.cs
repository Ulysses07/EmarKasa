using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Kredi erken kapamasını geri alma (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 4): erken kapama, iptal ettiği
/// taksitleri istek kaydında saklar; böylece önceden tek tek iptal edilmiş taksit geri alınırken yanlışlıkla canlanmaz.
/// Bugün 25 Eylül 2026.
/// </summary>
public class KrediErkenKapamaGeriAlmaTests
{
    private const string Yol = "/api/takip/krediler";

    /// <summary>Mevcut (çekimi kasaya girmeyen) kredi; ilk taksit verilen tarihte, sonrakiler aylık.</summary>
    private static Task<KrediTakipDto> Kredi(HttpClient c, DateOnly ilkTaksit, int sayi, decimal tutar) =>
        Post<KrediTakipDto>(c, Yol, new KrediTakipYaz(Guid.NewGuid(), "Banka kredisi", tutar * sayi, Today.AddMonths(-1), ilkTaksit, sayi, tutar, [1], MevcutKredi: true));

    private static Task<KrediTakipDto> Kapat(HttpClient c, KrediTakipDto kredi, DateOnly tarih, decimal tutar, Guid istekId) =>
        Post<KrediTakipDto>(c, $"{Yol}/{kredi.Id}/erken-kapat", new KrediKapatYaz(istekId, kredi.Surum, tarih, tutar, "Banka teklifi"));

    private static async Task<AyKilidiDto> AyiKapat(HttpClient c, DateOnly ay, bool ac = false)
    {
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        return await Post<AyKilidiDto>(c, ac ? "/api/ay-kilidi/ac" : "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, ay.Year, ay.Month, ac ? "Düzeltme" : "Ay tamamlandı"));
    }

    [Fact]
    public async Task Erken_kapama_iptal_ettigi_taksitleri_istek_kaydinda_saklar_once_iptal_edilmisi_saymaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        var altinci = kredi.Taksitler.Single(t => t.No == 6);
        var iptal = await c.PutAsJsonAsync($"{Yol}/{kredi.Id}/taksitler/{altinci.Id}",
            new KrediTaksitYaz(Guid.NewGuid(), kredi.Surum, altinci.Tarih, altinci.Tutar, altinci.Not, true, "Altıncı taksit kalktı"), TestContext.Current.CancellationToken);
        Assert.True(iptal.IsSuccessStatusCode, await iptal.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        kredi = (await iptal.Content.ReadFromJsonAsync<KrediTakipDto>(TestContext.Current.CancellationToken))!;
        var ucuncu = kredi.Taksitler.Single(t => t.No == 3);
        var istek = Guid.NewGuid();

        var kapali = await Kapat(c, kredi, ucuncu.Tarih, 500m, istek);

        var kapama = kapali.Taksitler.Single(t => t.Not == "Erken kapama: Banka teklifi");
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var kayit = db.FinansIstekler.Single(x => x.IstekId == istek);
        Assert.Equal("KrediKapat", kayit.Tur);
        Assert.Equal(kredi.Id, kayit.SonucId);
        var saklanan = JsonSerializer.Deserialize<KrediKapamaKaydi>(kayit.OncekiJson!)!;
        Assert.Equal(kapama.Id, saklanan.KapamaTaksitId);
        Assert.Equal(new[] { 3, 4, 5 }.Select(no => kredi.Taksitler.Single(t => t.No == no).Id).Order().ToList(), saklanan.IptalEdilenler);
    }
}
