using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Kasa kontrolü silme (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 2): kontrol saklanmış bir sayım anlık görüntüsüdür,
/// hiçbir rakam ondan türemez; yanlış girilen kontrol gerekçeyle silinir. Silinmiş kontrolün eski oluşturma ve açıklama istekleri
/// 500 yerine 409 alır; silme isteği "kontrolden beri değişenler"e girmez. Kayıt ay kilidi kapsamında değildir.
/// Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026, açılış kasası 1.000.
/// </summary>
public class KasaKontrolSilmeTests
{
    private const string Yol = "/api/kasa-kontrol";
    private const string Gerekce = "Yanlış sayım";

    private static async Task<KasaKontrolDto> Kontrol(HttpClient c, decimal gercek, string? not)
    {
        var preview = await Post<KasaKontrolOnizlemeDto>(c, $"{Yol}/onizleme", new KasaKontrolOnizle(gercek, not));
        return await Post<KasaKontrolDto>(c, Yol, new KasaKontrolYaz(Guid.NewGuid(), gercek, preview.KontrolOzeti, not));
    }

    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, KasaKontrolSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"{Yol}/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, KasaKontrolDto kontrol, string gerekce = Gerekce) =>
        Sil(c, kontrol.Id, new KasaKontrolSilYaz(Guid.NewGuid(), kontrol.Surum, gerekce));

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    private static async Task<List<KasaKontrolDto>> Liste(HttpClient c) =>
        (await c.GetFromJsonAsync<List<KasaKontrolDto>>(Yol, TestContext.Current.CancellationToken))!;

    private static async Task AyiKapat(HttpClient c, DateOnly ay)
    {
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        await Post<AyKilidiDto>(c, "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, ay.Year, ay.Month, "Ay tamamlandı"));
    }

    [Fact]
    public async Task Kasa_kontrolu_gerekceyle_silinir_rakamlar_degismez_denetimde_iz_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Akşam sayımı");
        var panel = await c.GetStringAsync("/api/rapor/panel", ct);
        var haftalik = await c.GetStringAsync("/api/rapor/haftalik", ct);

        var (durum, govde) = await Sil(c, kontrol);

        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Empty(await Liste(c));
        Assert.Equal(panel, await c.GetStringAsync("/api/rapor/panel", ct));
        Assert.Equal(haftalik, await c.GetStringAsync("/api/rapor/haftalik", ct));
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var iz = db.DenetimOlaylari.Where(o => o.Tur == "Sil" && o.Varlik == "KasaKontrol").ToList();
        var olay = Assert.Single(iz);
        Assert.Equal(kontrol.Id.ToString(), olay.VarlikId);
        Assert.Equal(Gerekce, olay.Gerekce);
    }

    [Fact]
    public async Task Ayni_istek_tekrari_204_farkli_icerik_409_eski_surum_409_silinmis_404()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Akşam sayımı");

        var eski = await Sil(c, kontrol.Id, new KasaKontrolSilYaz(Guid.NewGuid(), kontrol.Surum + 5, Gerekce));
        Assert.Equal(HttpStatusCode.Conflict, eski.Durum);
        Assert.Equal("Kontrol kaydı değişmiş. Yenileyin.", Hata(eski.Govde));
        Assert.Single(await Liste(c));

        var istek = new KasaKontrolSilYaz(Guid.NewGuid(), kontrol.Surum, Gerekce);
        var ilk = await Sil(c, kontrol.Id, istek);
        Assert.True(ilk.Durum == HttpStatusCode.NoContent, $"{ilk.Durum}: {ilk.Govde}");
        var tekrar = await Sil(c, kontrol.Id, istek);
        Assert.True(tekrar.Durum == HttpStatusCode.NoContent, $"{tekrar.Durum}: {tekrar.Govde}");

        var baska = await Sil(c, kontrol.Id, istek with { Aciklama = "Başka neden" });
        Assert.Equal(HttpStatusCode.Conflict, baska.Durum);
        Assert.Contains("ISTEK_KIMLIGI_CAKISMASI", baska.Govde);

        var yeni = await Sil(c, kontrol.Id, new KasaKontrolSilYaz(Guid.NewGuid(), kontrol.Surum, Gerekce));
        Assert.Equal(HttpStatusCode.NotFound, yeni.Durum);
        Assert.Equal("Kasa kontrolü bulunamadı.", Hata(yeni.Govde));
    }

    [Fact]
    public async Task Gerekcesiz_silme_400_kayit_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Akşam sayımı");

        var (durum, govde) = await Sil(c, kontrol, "  ");

        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Equal("Silme nedenini yazın.", Hata(govde));
        Assert.Equal(kontrol.Id, Assert.Single(await Liste(c)).Id);
    }

    [Fact]
    public async Task Cok_uzun_ya_da_gecersiz_karakterli_gerekce_400_kayit_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Akşam sayımı");

        var uzun = await Sil(c, kontrol, new string('a', 2001));
        Assert.Equal(HttpStatusCode.BadRequest, uzun.Durum);
        Assert.Equal("Silme nedeni en fazla 2000 karakter olabilir.", Hata(uzun.Govde));

        var gecersiz = await Sil(c, kontrol, "Yanlışsayım");
        Assert.Equal(HttpStatusCode.BadRequest, gecersiz.Durum);
        Assert.StartsWith("Silme nedeni: ", Hata(gecersiz.Govde));
        Assert.Equal(kontrol.Id, Assert.Single(await Liste(c)).Id);

        // Sınırdaki 2000 karakter geçerlidir.
        var sinir = await Sil(c, kontrol, new string('a', 2000));
        Assert.True(sinir.Durum == HttpStatusCode.NoContent, $"{sinir.Durum}: {sinir.Govde}");
    }

    [Fact]
    public async Task Kapali_ayda_da_silinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Akşam sayımı");
        ((SabitSaat)f.Saat!).Ayarla(Today.AddMonths(1));
        await AyiKapat(c, Month);

        var (durum, govde) = await Sil(c, kontrol);

        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Empty(await Liste(c));
    }

    [Fact]
    public async Task Silinmis_kontrolun_eski_kayit_ve_aciklama_istegi_409_alir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var onizleme = await Post<KasaKontrolOnizlemeDto>(c, $"{Yol}/onizleme", new KasaKontrolOnizle(990m, "Akşam sayımı"));
        var kayit = new KasaKontrolYaz(Guid.NewGuid(), 990m, onizleme.KontrolOzeti, "Akşam sayımı");
        var kontrol = await Post<KasaKontrolDto>(c, Yol, kayit);
        var aciklama = new KasaKontrolAciklamaYaz(Guid.NewGuid(), kontrol.Surum, "Bankaya yatırıldı");
        using var aciklamaYaniti = await c.PutAsJsonAsync($"{Yol}/{kontrol.Id}/aciklama", aciklama, ct);
        aciklamaYaniti.EnsureSuccessStatusCode();
        kontrol = (await aciklamaYaniti.Content.ReadFromJsonAsync<KasaKontrolDto>(ct))!;
        var (durum, govde) = await Sil(c, kontrol);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        using var kayitTekrari = await c.PostAsJsonAsync(Yol, kayit, ct);
        var kayitGovdesi = await kayitTekrari.Content.ReadAsStringAsync(ct);
        Assert.True(kayitTekrari.StatusCode == HttpStatusCode.Conflict, $"{kayitTekrari.StatusCode}: {kayitGovdesi}");
        Assert.Equal("Bu kasa kontrolü silinmiş.", Hata(kayitGovdesi));

        using var aciklamaTekrari = await c.PutAsJsonAsync($"{Yol}/{kontrol.Id}/aciklama", aciklama, ct);
        var aciklamaGovdesi = await aciklamaTekrari.Content.ReadAsStringAsync(ct);
        Assert.True(aciklamaTekrari.StatusCode == HttpStatusCode.Conflict, $"{aciklamaTekrari.StatusCode}: {aciklamaGovdesi}");
        Assert.Equal("Bu kasa kontrolü silinmiş.", Hata(aciklamaGovdesi));
    }

    [Fact]
    public async Task Silme_istegi_kontrolden_beri_degisenlere_girmez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var k1 = await Kontrol(c, 990m, "Birinci sayım");
        var k2 = await Kontrol(c, 980m, "İkinci sayım");
        var (durum, govde) = await Sil(c, k2);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        var sonra = (await c.GetFromJsonAsync<KasaKontrolSonrasiDto>($"{Yol}/{k1.Id}/sonrasi", ct))!;

        Assert.DoesNotContain(sonra.Istekler, i => i.Tur == "KasaKontrolSil");
        Assert.DoesNotContain(sonra.Degisiklikler, d => d.Varlik == "KasaKontrol");
    }

    [Fact]
    public async Task Alici_silme_istegi_kontrolden_beri_degisenlere_girmez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Sayım");
        using var ekleme = await c.PostAsJsonAsync("/api/alicilar", new AliciYaz("alici-1", "Alıcı 1", "alici-sifre-1"), ct);
        ekleme.EnsureSuccessStatusCode();
        var hesap = (await ekleme.Content.ReadFromJsonAsync<AliciDto>(ct))!;
        using var silme = new HttpRequestMessage(HttpMethod.Delete, $"/api/alicilar/{hesap.Id}")
        { Content = JsonContent.Create(new AliciSilYaz(Guid.NewGuid(), hesap.Kullanici, hesap.Aktif, "Yanlış hesap")) };
        using var silmeYaniti = await c.SendAsync(silme, ct);
        Assert.Equal(HttpStatusCode.NoContent, silmeYaniti.StatusCode);

        var sonra = (await c.GetFromJsonAsync<KasaKontrolSonrasiDto>($"{Yol}/{kontrol.Id}/sonrasi", ct))!;

        Assert.DoesNotContain(sonra.Istekler, i => i.Tur == "AliciSil");
    }

    [Fact]
    public async Task Tek_mali_kayit_silinince_takip_baslangici_yeniden_degistirilebilir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Sayım");
        var yeniBaslangic = new { takipBaslangic = Month.AddMonths(-4), kasaAcilisDevri = 1000m };

        using var once = await c.PutAsJsonAsync("/api/ayarlar", yeniBaslangic, ct);
        Assert.Equal(HttpStatusCode.Conflict, once.StatusCode);

        var (durum, govde) = await Sil(c, kontrol);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        using var sonra = await c.PutAsJsonAsync("/api/ayarlar", yeniBaslangic, ct);
        Assert.Equal(HttpStatusCode.OK, sonra.StatusCode);
    }

    [Fact]
    public async Task Izleyici_kontrolu_silemez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kontrol = await Kontrol(c, 990m, "Akşam sayımı");
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-kontrol-sifresi" }, ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-kontrol-sifresi" }, ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, kontrol)).Durum);
        Assert.Single(await Liste(c));
    }
}
