using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Aylık gider şablonu silme (docs/specs/2026-11-30-aylik-gider-sablonu-silme.md): yanlış girilen şablon gerekçeyle silinir; şablon,
/// sürümleri ve iptal edilmiş ödeme kayıtları kalkar, planlanan aylık satırları her ayda kaybolur, denetim kaydında iz kalır. Kayıtlı
/// (iptal edilmemiş) ödemesi olan şablon silinmez: önce ödeme iptal edilir. Kilitli aya etkisi olan şablon silinemez; sürüm ve istek
/// kimliği korunur; izleyici silemez. Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026, açılış kasası 1.000.
/// </summary>
public class AylikGiderSablonuSilmeTests
{
    private const string Yol = "/api/aylik-giderler/sablonlar";

    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, AylikGiderSablonSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"{Yol}/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    private static Task<AylikGiderSablonDto> Sablon(HttpClient c, string ad, decimal tutar = 100m, DateOnly? gecerliAy = null) =>
        Post<AylikGiderSablonDto>(c, Yol, new AylikGiderSablonYaz(Guid.NewGuid(), 0, ad, "Kira", tutar, 5, "Genel", [], gecerliAy ?? Month));

    private static async Task<AylikGiderAyDto> Ay(HttpClient c, DateOnly ay) =>
        (await c.GetFromJsonAsync<AylikGiderAyDto>($"/api/aylik-giderler?yil={ay.Year}&ay={ay.Month}", TestContext.Current.CancellationToken))!;

    private static async Task<List<AylikGiderSablonDto>> Sablonlar(HttpClient c) =>
        (await c.GetFromJsonAsync<List<AylikGiderSablonDto>>(Yol, TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task Silinen_sablonun_planlanan_satirlari_ve_iptal_kayitlari_kalkar_denetimde_iz_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kalan = await Sablon(c, "Elektrik", 40m);
        var sablon = await Sablon(c, "Yanlış kira", 100m);
        // Şablon ileri ay için güncellenmiş (iki sürüm), bu ayın ödemesi kaydedilip iptal edilmiş (iptal kaydı ay listesinde görünür).
        var guncel = await c.PutAsJsonAsync($"{Yol}/{sablon.Id}", new AylikGiderSablonYaz(Guid.NewGuid(), sablon.Surum, "Yanlış kira", "Kira", 150m, 5, "Genel", [], Month.AddMonths(1)),
            TestContext.Current.CancellationToken);
        guncel.EnsureSuccessStatusCode();
        sablon = (await guncel.Content.ReadFromJsonAsync<AylikGiderSablonDto>(TestContext.Current.CancellationToken))!;
        var odeme = await Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{sablon.Id}/ode", new AylikGiderOdemeYaz(Guid.NewGuid(), 1, Month.Year, Month.Month, Today));
        await Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/odemeler/{odeme.OdemeId}/iptal", new AylikGiderIptalYaz(Guid.NewGuid(), "Yanlış ödeme"));
        Assert.Equal(140m, (await Ay(c, Month)).PlanlananToplam);
        Assert.Single((await Ay(c, Month)).Iptaller);
        var kasa = (await Panel(c)).GuncelKasa;

        var (durum, govde) = await Sil(c, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum, "Yanlış şablon girildi"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        var buAy = await Ay(c, Month);
        Assert.Equal(["Elektrik"], buAy.Kayitlar.Select(k => k.Ad));
        Assert.Equal((40m, 0m), (buAy.PlanlananToplam, buAy.OdenenToplam));
        Assert.Empty(buAy.Iptaller);
        Assert.Equal(["Elektrik"], (await Ay(c, Month.AddMonths(1))).Kayitlar.Select(k => k.Ad));
        Assert.Equal([kalan.Id], (await Sablonlar(c)).Select(s => s.Id));
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);

        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        Assert.False(db.AylikGiderSablonlar.Any(s => s.Id == sablon.Id));
        Assert.False(db.AylikGiderRevizyonlar.Any(r => r.SablonId == sablon.Id));
        Assert.False(db.AylikGiderOdemeler.Any(p => p.SablonId == sablon.Id));
        Assert.True(db.AylikGiderRevizyonlar.Any(r => r.SablonId == kalan.Id));
        var iz = db.DenetimOlaylari.Where(o => o.Tur == "Sil").ToList().Where(o => o.Varlik.StartsWith("AylikGider", StringComparison.Ordinal)).ToList();
        Assert.Equal(["AylikGiderOdeme", "AylikGiderRevizyon", "AylikGiderRevizyon", "AylikGiderSablon"], iz.Select(o => o.Varlik).Order(StringComparer.Ordinal));
        Assert.All(iz, o => Assert.Equal("Yanlış şablon girildi", o.Gerekce));
        Assert.Equal(sablon.Id.ToString(), Assert.Single(iz, o => o.Varlik == "AylikGiderSablon").VarlikId);
    }

    [Fact]
    public async Task Kayitli_odemesi_olan_sablon_silinmez_odeme_iptal_edilince_silinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var sablon = await Sablon(c, "Kira");
        var odemeIstegi = Payment(sablon);
        var odeme = await Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{sablon.Id}/ode", odemeIstegi);
        Assert.Equal(900m, (await Panel(c)).GuncelKasa);

        var (durum, govde) = await Sil(c, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal($"Bu şablonun kaydedilmiş ödemeleri var: {Month:MM.yyyy}. Şablonu silmeden önce bu ödemeleri \"Ödemeyi iptal et\" ile iptal edin.", Hata(govde));
        Assert.Single(await Sablonlar(c));
        Assert.Equal("Odendi", Assert.Single((await Ay(c, Month)).Kayitlar).Durum);
        Assert.Equal(900m, (await Panel(c)).GuncelKasa);

        var iptalIstegi = new AylikGiderIptalYaz(Guid.NewGuid(), "Yanlış ödeme");
        await Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/odemeler/{odeme.OdemeId}/iptal", iptalIstegi);
        (durum, govde) = await Sil(c, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum, "Yanlış giriş"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Empty(await Sablonlar(c));
        Assert.Empty((await Ay(c, Month)).Kayitlar);
        Assert.Equal(1000m, (await Panel(c)).GuncelKasa);

        // Silinen şablonun ödeme ve iptal istekleri tekrarlanırsa (iptal kaydı şablonla kalktı) okunur 404 döner; kasa değişmez.
        var ct = TestContext.Current.CancellationToken;
        foreach (var tekrar in new[] { await c.PostAsJsonAsync($"/api/aylik-giderler/{sablon.Id}/ode", odemeIstegi, ct),
            await c.PostAsJsonAsync($"/api/aylik-giderler/odemeler/{odeme.OdemeId}/iptal", iptalIstegi, ct) })
        {
            Assert.Equal(HttpStatusCode.NotFound, tekrar.StatusCode);
            Assert.Equal("Şablon silinmiş.", Hata(await tekrar.Content.ReadAsStringAsync(ct)));
        }
        Assert.Equal(1000m, (await Panel(c)).GuncelKasa);
    }

    [Fact]
    public async Task Ayni_istek_tekrari_204_alir_farkli_icerikle_409_eski_surum_409_silinmis_sablon_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kayit = new AylikGiderSablonYaz(Guid.NewGuid(), 0, "Kira", "Kira", 100m, 5, "Genel", [], Month);
        var sablon = await Post<AylikGiderSablonDto>(c, Yol, kayit);
        var guncel = await c.PutAsJsonAsync($"{Yol}/{sablon.Id}", kayit with { IstekId = Guid.NewGuid(), Surum = sablon.Surum, Tutar = 120m }, ct);
        guncel.EnsureSuccessStatusCode();
        var (durum, govde) = await Sil(c, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum, "Eski sürüm"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Kayıt değişmiş. Yenileyip tekrar deneyin.", Hata(govde));

        var istek = new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum + 1, "Yanlış giriş");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, sablon.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, sablon.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(c, sablon.Id, istek with { Aciklama = "Başka" })).Durum);
        (durum, govde) = await Sil(c, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum + 1, "Yine"));
        Assert.Equal(HttpStatusCode.NotFound, durum);
        Assert.Equal("Şablon bulunamadı.", Hata(govde));

        // Silinmiş şablonun kayıt isteği tekrarlanırsa (yanıtı kaybolmuş istemci) sunucu hatası değil, okunur 404 alır.
        var tekrar = await c.PostAsJsonAsync(Yol, kayit, ct);
        Assert.Equal(HttpStatusCode.NotFound, tekrar.StatusCode);
        Assert.Equal("Şablon silinmiş.", Hata(await tekrar.Content.ReadAsStringAsync(ct)));
    }

    [Fact]
    public async Task Gerekcesiz_silme_400_sablon_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var sablon = await Sablon(c, "Kira");
        var (durum, govde) = await Sil(c, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum, "  "));
        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Equal("Silme nedenini yazın.", Hata(govde));
        Assert.Single(await Sablonlar(c));
    }

    /// <summary>Kapanmış ay değişmez: planı kilitli aya düşen şablon silinemez (o ayın aylık gider listesi değişirdi). Kilit sonrası
    /// geçerli olan şablon kilit varken de silinir.</summary>
    [Fact]
    public async Task Kilitli_aya_etkisi_olan_sablon_silinemez_kilitten_sonraki_sablon_silinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var agustos = Month.AddMonths(-1);
        int eskiId;
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            var t = new AylikGiderSablonEntity();
            db.AylikGiderSablonlar.Add(t);
            db.SaveChanges();
            db.AylikGiderRevizyonlar.Add(new AylikGiderRevizyonEntity { SablonId = t.Id, Surum = 1, Ad = "Eski kira", Tur = "Kira", Tutar = 100, OdemeGunu = 1, GecerliAy = agustos });
            db.SaveChanges();
            eskiId = t.Id;
        }
        var yeni = await Sablon(c, "Yeni kira", 50m);
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        await Post<AyKilidiDto>(c, "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, agustos.Year, agustos.Month, "Ay tamamlandı"));

        var (durum, govde) = await Sil(c, eskiId, new AylikGiderSablonSilYaz(Guid.NewGuid(), 1, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.StartsWith($"{agustos.AddMonths(1).AddDays(-1):yyyy-MM-dd} tarihine kadar dönem kilitli.", Hata(govde), StringComparison.Ordinal);
        Assert.Equal(["Eski kira"], (await Ay(c, agustos)).Kayitlar.Select(k => k.Ad));

        (durum, govde) = await Sil(c, yeni.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), yeni.Surum, "Yanlış giriş"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Equal(["Eski kira"], (await Ay(c, Month)).Kayitlar.Select(k => k.Ad));
        Assert.Equal([eskiId], (await Sablonlar(c)).Select(s => s.Id));
    }

    [Fact]
    public async Task Izleyici_sablonu_silemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var sablon = await Sablon(c, "Kira");
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-sablon-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-sablon-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, sablon.Id, new AylikGiderSablonSilYaz(Guid.NewGuid(), sablon.Surum, "Deneme"))).Durum);
        Assert.Single(await Sablonlar(c));
    }
}
