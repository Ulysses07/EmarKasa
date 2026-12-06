using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Servisler;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.TestOrtak.TestExcel;

namespace Kasa.Api.Tests;

/// <summary>Excel okuma sırası uygulama örneğine özgüdür: bir sunucunun dolu sırası başka bir sunucuyu (aynı süreçteki
/// paralel test fabrikalarını) 429'a düşürmez; tek sunucuda sınır (2) ve ileti aynıdır.</summary>
public class ExcelOkumaSirasiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<HttpResponseMessage> Yukle(HttpClient c)
    {
        var dosya = Xlsx(("H", [["Tarih", "Açıklama", "Tutar (TL)"], [KasaWebFactory.VarsayilanBugun, "KARGO FİRMASI", -100]]));
        using var form = new MultipartFormDataContent { { new StringContent("Banka"), "kaynak" }, { new StringContent("Akbank"), "banka" }, { new StringContent("Ana hesap"), "hesapAdi" }, { new ByteArrayContent(dosya), "dosya", "a.xlsx" } };
        return await c.PostAsync("/api/ekstre-aktar/yukle", form, Ct);
    }

    /// <summary>Sırada <paramref name="adet"/> okuma tutar: her biri girdiğinde haber verir, bırakılana kadar bekler.</summary>
    private static async Task<(ManualResetEventSlim Birak, Task[] Isler)> Doldur(ExcelOkumaSirasi sira, int adet)
    {
        var birak = new ManualResetEventSlim();
        var girildi = new SemaphoreSlim(0);
        var isler = Enumerable.Range(0, adet).Select(_ => sira.Isle(() => { girildi.Release(); birak.Wait(TimeSpan.FromSeconds(60)); return 0; }, Ct)).ToArray<Task>();
        for (var i = 0; i < adet; i++)
            Assert.True(await girildi.WaitAsync(TimeSpan.FromSeconds(20), Ct), "Okuma sıraya girmedi.");
        return (birak, isler);
    }

    [Fact]
    public async Task Bir_sunucunun_dolu_sirasi_baska_sunucuyu_429a_dusurmez()
    {
        await using var a = KasaWebFactory.Sabit(KasaWebFactory.VarsayilanBugun);
        await using var b = KasaWebFactory.Sabit(KasaWebFactory.VarsayilanBugun);
        using var ca = await a.EditorClientAsync();
        using var cb = await b.EditorClientAsync();
        var (birak, isler) = await Doldur(a.Services.GetRequiredService<ExcelOkumaSirasi>(), 2);
        try
        {
            using var yanitB = await Yukle(cb);
            Assert.True(yanitB.IsSuccessStatusCode, $"B sunucusu A'nın sırasından etkilendi: {(int)yanitB.StatusCode} {await yanitB.Content.ReadAsStringAsync(Ct)}");
            // Aynı sunucuda sınır korunur: üçüncü okuma beklemeden aynı iletiyle 429.
            using var yanitA = await Yukle(ca);
            Assert.Equal(HttpStatusCode.TooManyRequests, yanitA.StatusCode);
            Assert.Equal("Başka belgeler okunuyor. Kısa süre sonra tekrar deneyin.", (await yanitA.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hata").GetString());
        }
        finally { birak.Set(); }
        await Task.WhenAll(isler);
    }
}
