using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AlisIsAkisiTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Alıcı hesabı silme (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 3): editör, alışı olmayan hesabı gerekçeyle siler;
/// alışı olan ya da ekrandan sonra değişmiş hesap 409 alır; açık oturum sonraki istekte kapanır; izleyici ve alıcı silemez.
/// </summary>
public class AliciSilmeTests
{
    private const string Sifre = "alici-sifre-1";

    private static async Task<AliciDto> Ekle(HttpClient editor, string kullanici = "alici-1")
    {
        using var yanit = await editor.PostAsJsonAsync("/api/alicilar", new AliciYaz(kullanici, "Alıcı " + kullanici, Sifre), TestContext.Current.CancellationToken);
        yanit.EnsureSuccessStatusCode();
        return (await yanit.Content.ReadFromJsonAsync<AliciDto>(TestContext.Current.CancellationToken))!;
    }

    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, AliciSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"/api/alicilar/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, AliciDto hesap, string gerekce = "Yanlış hesap") =>
        Sil(c, hesap.Id, new AliciSilYaz(Guid.NewGuid(), hesap.Kullanici, hesap.Aktif, gerekce));

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    private static async Task<List<int>> Kimlikler(HttpClient editor) =>
        (await editor.GetFromJsonAsync<List<AliciDto>>("/api/alicilar", TestContext.Current.CancellationToken))!.Select(a => a.Id).ToList();

    [Fact]
    public async Task Alissiz_alici_gerekceyle_silinir_listeden_kalkar_denetimde_iz_kalir()
    {
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var kalan = await Ekle(editor, "alici-2");
        var hesap = await Ekle(editor);

        var (durum, govde) = await Sil(editor, hesap);

        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        Assert.Equal([kalan.Id], await Kimlikler(editor));
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var iz = db.DenetimOlaylari.Where(o => o.Tur == "Sil" && o.Varlik == "Alici" && o.VarlikId == hesap.Id.ToString()).ToList();
        Assert.Equal("Yanlış hesap", Assert.Single(iz).Gerekce);
    }

    [Fact]
    public async Task Alisi_olan_alici_silinmez_ileti_alis_sayisini_soyler()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        await Prepare(editor);
        using var alici = await Buyer(f, editor, "alici1");
        var kanallar = (await editor.GetFromJsonAsync<List<AlisKanalDto>>("/api/alis/kanallar", ct))!;
        (await alici.PostAsJsonAsync("/api/alis", Draft(kanallar), ct)).EnsureSuccessStatusCode();
        (await alici.PostAsJsonAsync("/api/alis", Draft(kanallar), ct)).EnsureSuccessStatusCode();
        var hesap = Assert.Single(await editor.GetFromJsonAsync<List<AliciDto>>("/api/alicilar", ct) ?? []);

        var (durum, govde) = await Sil(editor, hesap);

        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Bu alıcının 2 alışı var; önce alışları Alışlar ekranından silin ya da hesabı pasif bırakın.", Hata(govde));
        Assert.Equal([hesap.Id], await Kimlikler(editor));
    }

    [Fact]
    public async Task Silinen_alicinin_acik_oturumu_sonraki_istekte_reddedilir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);
        using var alici = f.CreateClient();
        (await alici.PostAsJsonAsync("/api/auth/login", new { kullanici = hesap.Kullanici, sifre = Sifre }, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await alici.GetAsync("/api/alis", ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Sil(editor, hesap)).Durum);

        Assert.Equal(HttpStatusCode.Unauthorized, (await alici.GetAsync("/api/alis", ct)).StatusCode);
    }

    [Fact]
    public async Task Ayni_istek_tekrari_204_farkli_icerik_409_degismis_hesap_409_silinmis_404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);
        (await editor.PutAsJsonAsync($"/api/alicilar/{hesap.Id}", new AliciYaz(hesap.Kullanici, hesap.Ad, null, false), ct)).EnsureSuccessStatusCode();

        var (eskiDurum, eskiGovde) = await Sil(editor, hesap);
        Assert.Equal(HttpStatusCode.Conflict, eskiDurum);
        Assert.Equal("Alıcı hesabı değişmiş. Yenileyip tekrar deneyin.", Hata(eskiGovde));
        Assert.Equal([hesap.Id], await Kimlikler(editor));

        var istek = new AliciSilYaz(Guid.NewGuid(), hesap.Kullanici.ToUpperInvariant(), false, "Yanlış hesap");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(editor, hesap.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(editor, hesap.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(editor, hesap.Id, istek with { Aciklama = "Başka neden" })).Durum);
        var (yeniDurum, yeniGovde) = await Sil(editor, hesap.Id, istek with { IstekId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, yeniDurum);
        Assert.Equal("Alıcı bulunamadı.", Hata(yeniGovde));
    }

    [Fact]
    public async Task Gerekcesiz_silme_400_hesap_kalir()
    {
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);

        var (durum, govde) = await Sil(editor, hesap, "   ");
        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Equal("Silme nedenini yazın.", Hata(govde));
        Assert.Equal(HttpStatusCode.BadRequest, (await Sil(editor, hesap, new string('a', 2001))).Durum);
        Assert.Equal([hesap.Id], await Kimlikler(editor));
    }

    [Fact]
    public async Task Kullanici_adi_ekrandan_sonra_degismisse_409_hesap_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);
        (await editor.PutAsJsonAsync($"/api/alicilar/{hesap.Id}", new AliciYaz("alici-yeni", hesap.Ad, null, hesap.Aktif), ct)).EnsureSuccessStatusCode();

        // İstemci hesabı eski kullanıcı adıyla okumuştu.
        var (durum, govde) = await Sil(editor, hesap);

        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Alıcı hesabı değişmiş. Yenileyip tekrar deneyin.", Hata(govde));
        Assert.Equal([hesap.Id], await Kimlikler(editor));
    }

    [Fact]
    public async Task Cok_uzun_ya_da_gecersiz_karakterli_gerekce_400_hesap_kalir()
    {
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);

        var uzun = await Sil(editor, hesap, new string('a', 2001));
        Assert.Equal(HttpStatusCode.BadRequest, uzun.Durum);
        Assert.Equal("Silme nedeni en fazla 2000 karakter olabilir.", Hata(uzun.Govde));
        var gecersiz = await Sil(editor, hesap, "Yanlışhesap");
        Assert.Equal(HttpStatusCode.BadRequest, gecersiz.Durum);
        Assert.StartsWith("Silme nedeni: ", Hata(gecersiz.Govde));
        Assert.Equal([hesap.Id], await Kimlikler(editor));
    }

    [Fact]
    public async Task Ayni_istek_kimligi_farkli_icerikle_kullanilirsa_istek_kimligi_cakismasi_kodu_doner()
    {
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);
        var istek = new AliciSilYaz(Guid.NewGuid(), hesap.Kullanici, hesap.Aktif, "Yanlış hesap");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(editor, hesap.Id, istek)).Durum);

        var (durum, govde) = await Sil(editor, hesap.Id, istek with { Aciklama = "Başka neden" });

        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Contains("ISTEK_KIMLIGI_CAKISMASI", govde);
    }

    [Fact]
    public async Task Izleyici_ve_alici_hesap_silemez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = new KasaWebFactory();
        using var editor = await f.EditorClientAsync();
        var hesap = await Ekle(editor);
        (await editor.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-alici-sifresi" }, ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-alici-sifresi" }, ct)).EnsureSuccessStatusCode();
        using var alici = f.CreateClient();
        (await alici.PostAsJsonAsync("/api/auth/login", new { kullanici = hesap.Kullanici, sifre = Sifre }, ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, hesap)).Durum);
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(alici, hesap)).Durum);
        Assert.Equal([hesap.Id], await Kimlikler(editor));
    }
}
