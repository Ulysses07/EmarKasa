using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Kasa.Core.Kodlar;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Kredi silme (docs/specs/2026-11-30-kredi-silme.md): yanlış girilen kredi gerekçeyle silinir; kredi, takip kaydı, taksit planı ve
/// kasaya etkisi kalkar, denetim kaydında iz kalır, krediye ait bildirimler iptal olur. Kilitli aya etkisi olan kredi silinemez;
/// sürüm ve istek kimliği korunur; izleyici silemez. Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026, açılış kasası 1.000.
/// </summary>
public class KrediSilmeTests
{
    private const string Yol = "/api/takip/krediler";

    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, KrediSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"{Yol}/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    /// <summary>Çekimi temmuzda, ilk taksidi ağustosta (ağustos ve eylül taksitleri işlenmiş) iki kanallı ortak kredi.</summary>
    private static Task<KrediTakipDto> Kredi(HttpClient c, string ad = "Yanlış kredi") =>
        Post<KrediTakipDto>(c, Yol, new KrediTakipYaz(Guid.NewGuid(), ad, 10_000m, Today.AddMonths(-2), Today.AddMonths(-1), 6, 1_800m, [1, 2]));

    [Fact]
    public async Task Silinen_kredinin_kasa_ve_kanal_etkisi_kalkar_kayitlari_temizlenir_denetimde_iz_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var kalan = await Kredi(c, "Doğru kredi");
        var ortada = await Panel(c);
        var kredi = await Kredi(c);
        Assert.Equal(ortada.GuncelKasa + 10_000m - 2 * 1_800m, (await Panel(c)).GuncelKasa);

        var (durum, govde) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yanlış tutarla girildi"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        var sonra = await Panel(c);
        Assert.Equal(ortada.GuncelKasa, sonra.GuncelKasa);
        Assert.Equal(ortada.Kanallar.Select(k => (k.Kanal, k.Bakiye)), sonra.Kanallar.Select(k => (k.Kanal, k.Bakiye)));
        Assert.NotEqual(once.GuncelKasa, sonra.GuncelKasa);   // öteki kredinin etkisi yerinde
        Assert.Equal([kalan.Id], (await c.GetFromJsonAsync<List<KrediTakipDto>>(Yol, ct))!.Select(k => k.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"{Yol}/{kredi.Id}", ct)).StatusCode);

        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        Assert.False(db.Krediler.Any(k => k.Id == kredi.Id));
        Assert.False(db.TakipKrediler.Any(k => k.KrediId == kredi.Id));
        Assert.False(db.TakipKrediTaksitler.Any(t => t.KrediId == kredi.Id));
        Assert.False(db.HesapHareketler.Any(h => h.KrediId == kredi.Id));
        Assert.True(db.TakipKrediTaksitler.Any(t => t.KrediId == kalan.Id));
        var iz = db.DenetimOlaylari.Where(o => o.Tur == "Sil" && o.Varlik == "Kredi" && o.VarlikId == kredi.Id.ToString()).ToList();
        Assert.Single(iz);
        Assert.Equal("Yanlış tutarla girildi", iz[0].Gerekce);
    }

    [Fact]
    public async Task Ayni_istek_tekrari_204_alir_farkli_icerikle_409_eski_surum_409()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c);
        var istek = new KrediSilYaz(Guid.NewGuid(), kredi.Surum + 5, "Eski sürüm");
        var (durum, govde) = await Sil(c, kredi.Id, istek);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Kayıt değişmiş. Yenileyip tekrar deneyin.", Hata(govde));

        istek = new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yanlış giriş");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, kredi.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, kredi.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(c, kredi.Id, istek with { Aciklama = "Başka" })).Durum);
        (durum, govde) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yine"));
        Assert.Equal(HttpStatusCode.NotFound, durum);
        Assert.Equal("Kredi bulunamadı.", Hata(govde));
    }

    [Fact]
    public async Task Gerekcesiz_silme_400_kredi_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c);
        var (durum, _) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "  "));
        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Single((await c.GetFromJsonAsync<List<KrediTakipDto>>(Yol, TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task Kilitli_aya_etkisi_olan_kredi_silinemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c);
        var agustos = Month.AddMonths(-1);
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        await Post<AyKilidiDto>(c, "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, agustos.Year, agustos.Month, "Ay tamamlandı"));
        var kasa = (await Panel(c)).GuncelKasa;

        var (durum, govde) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.StartsWith($"{agustos.AddMonths(1).AddDays(-1):yyyy-MM-dd} tarihine kadar dönem kilitli.", Hata(govde), StringComparison.Ordinal);
        Assert.Single((await c.GetFromJsonAsync<List<KrediTakipDto>>(Yol, TestContext.Current.CancellationToken))!);
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);
    }

    [Fact]
    public async Task Mevcut_kredi_silinir_kasa_degismez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kasa = (await Panel(c)).GuncelKasa;
        var kredi = await Post<KrediTakipDto>(c, Yol, new KrediTakipYaz(Guid.NewGuid(), "Önceden çekilmiş", 50_000m, Today.AddYears(-1), Today.AddDays(10), 8, 2_000m, [1], true));
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yanlış giriş"))).Durum);
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);
        Assert.Empty((await c.GetFromJsonAsync<List<KrediTakipDto>>(Yol, TestContext.Current.CancellationToken))!);
    }

    /// <summary>Hatırlatmayı gerçek üretici (BildirimServisi) yazar: Tur olay türüdür ("Taksit"), kredi hedefte (/#loans/{id}) durur.
    /// Silme anında o kredinin hatırlatmaları iptal olur (önceki günlerinki de: günlük yenileme yalnız bugünü uzlaştırır).</summary>
    [Fact]
    public async Task Kredinin_uretilmis_hatirlatmalari_iptal_olur_baskasininki_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        KrediTakipYaz Yaz(string ad) => new(Guid.NewGuid(), ad, 1_000m, Today.AddDays(-5), Today.AddDays(3), 3, 100m, [1]);
        var kredi = await Post<KrediTakipDto>(c, Yol, Yaz("Silinecek"));
        var kalan = await Post<KrediTakipDto>(c, Yol, Yaz("Kalan"));
        using (var kapsam = f.Services.CreateScope())
            await ActivatorUtilities.CreateInstance<BildirimServisi>(kapsam.ServiceProvider, NullLogger<BildirimServisi>.Instance).Yenile(ct);
        List<BildirimEntity> Aktif()
        {
            using var kapsam = f.Services.CreateScope();
            return [.. kapsam.ServiceProvider.GetRequiredService<KasaDbContext>().Set<BildirimEntity>().Where(b => !b.Iptal)];
        }
        var silinecek = Assert.Single(Aktif(), b => b.Hedef == $"/#loans/{kredi.Id}");
        Assert.Equal(TakipOlayTurleri.Taksit, silinecek.Tur);
        Assert.Single(Aktif(), b => b.Hedef == $"/#loans/{kalan.Id}");

        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yanlış giriş"))).Durum);

        Assert.DoesNotContain(Aktif(), b => b.Hedef == $"/#loans/{kredi.Id}");
        Assert.Single(Aktif(), b => b.Hedef == $"/#loans/{kalan.Id}");
    }

    /// <summary>Takibe geçirilmemiş eski model kredi (çekimi ve taksitleri bellekte türer) de sürüm 0 ile silinir; geçmiş etkisi kalkar.</summary>
    [Fact]
    public async Task Eski_model_kredi_silinir_kasa_etkisi_kalkar()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kasa = (await Panel(c)).GuncelKasa;
        var kredi = EskiFinansTohumu.Kredi(f, new KrediYazDto("Eski kredi", 12_000m, Today.AddMonths(-2), 6, 1_100m, 15, "MEZAT"));
        Assert.NotEqual(kasa, (await Panel(c)).GuncelKasa);
        var (durum, govde) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), 0, "Yanlış giriş"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);
    }

    [Fact]
    public async Task Eski_surumden_odeme_kaydi_olan_kredi_silinmez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = EskiFinansTohumu.Kredi(f, new KrediYazDto("Ödemeli eski kredi", 12_000m, Today.AddMonths(-2), 6, 1_100m, 15, "MEZAT"));
        var odeme = EskiFinansTohumu.Kaydet(f, new IslemEntity { Tarih = Today.AddDays(-10), Cari = "Kredi taksidi", TutarTl = 1_100m, Kanal = "MEZAT", Tip = Kasa.Core.GiderTipi.Cari });
        EskiFinansTohumu.Kaydet(f, new KrediTaksitOdemeEntity { KrediId = kredi.Id, TaksitNo = 1, IslemId = odeme.Id });
        var (durum, govde) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), 0, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Bu kredinin eski sürümden kalan ödeme kayıtları var; silinemez. Krediyi arşivleyin.", Hata(govde));
        using var kapsam = f.Services.CreateScope();
        Assert.True(kapsam.ServiceProvider.GetRequiredService<KasaDbContext>().Krediler.Any(k => k.Id == kredi.Id));
    }

    [Fact]
    public async Task Izleyici_krediyi_silemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c);
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-kredi-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-kredi-sifresi" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Deneme"))).Durum);
        Assert.Single((await c.GetFromJsonAsync<List<KrediTakipDto>>(Yol, TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task Silinmis_kredinin_eski_istegi_tekrar_gelince_409_alir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var acilis = new KrediTakipYaz(Guid.NewGuid(), "Yanlış kredi", 10_000m, Today.AddMonths(-2), Today.AddMonths(-1), 6, 1_800m, [1, 2]);
        var kredi = await Post<KrediTakipDto>(c, Yol, acilis);
        var arsiv = new TakipDurumYaz(Guid.NewGuid(), kredi.Surum, false, "Arşivlendi");
        kredi = await Post<KrediTakipDto>(c, $"{Yol}/{kredi.Id}/durum", arsiv);
        var (durum, govde) = await Sil(c, kredi.Id, new KrediSilYaz(Guid.NewGuid(), kredi.Surum, "Yanlış girildi"));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        using var acilisTekrari = await c.PostAsJsonAsync(Yol, acilis, ct);
        var acilisGovdesi = await acilisTekrari.Content.ReadAsStringAsync(ct);
        Assert.True(acilisTekrari.StatusCode == HttpStatusCode.Conflict, $"{acilisTekrari.StatusCode}: {acilisGovdesi}");
        Assert.Equal("Bu kayıt silinmiş.", Hata(acilisGovdesi));

        using var arsivTekrari = await c.PostAsJsonAsync($"{Yol}/{kredi.Id}/durum", arsiv, ct);
        var arsivGovdesi = await arsivTekrari.Content.ReadAsStringAsync(ct);
        Assert.True(arsivTekrari.StatusCode == HttpStatusCode.Conflict, $"{arsivTekrari.StatusCode}: {arsivGovdesi}");
        Assert.Equal("Bu kayıt silinmiş.", Hata(arsivGovdesi));
    }
}
