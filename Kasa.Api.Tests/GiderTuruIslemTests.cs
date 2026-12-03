using Kasa.Core;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Kasa.Core.Kodlar;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kasa.Api.Tests;

/// <summary>Gider türü işlem uçları (docs/specs/2026-12-02-gider-turleri.md "API"): yazma kuralı (eski istemci), türünü değiştir,
/// liste süzgeci ve dışa aktarma. Tür yalnız sınıflandırmadır; hiçbir tutarı ya da raporu değiştirmez. Hepsi uydurma veridir.</summary>
public class GiderTuruIslemTests
{
    private static DateOnly Bugun => KasaWebFactory.VarsayilanBugun;
    private static DateOnly Gun => Bugun.AddDays(-6);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Fabrika : KasaWebFactory
    {
        public DegisenPdf Pdf { get; } = new();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services => { services.RemoveAll<IPdfMetinOkuyucu>(); services.AddSingleton<IPdfMetinOkuyucu>(Pdf); });
        }
    }
    private sealed class DegisenPdf : IPdfMetinOkuyucu
    {
        public string Metin { get; set; } = "";
        public Task<string> OkuAsync(byte[] pdf, CancellationToken ct) => Task.FromResult(Metin);
    }

    private static async Task<HttpClient> Editor(KasaWebFactory f)
    {
        var c = await f.EditorClientAsync();
        (await c.PutAsJsonAsync("/api/ayarlar", new { takipBaslangic = new DateOnly(Bugun.Year, 1, 1), kasaAcilisDevri = 1000m }, Ct)).EnsureSuccessStatusCode();
        return c;
    }

    private static object Govde(string cari, decimal tutar, DateOnly? tarih = null) =>
        new { tarih = tarih ?? Gun, cari, tutarTl = tutar, kanal = "Ortak", tip = "Cari" };

    private static async Task<JsonElement> Yaz(HttpClient c, HttpMethod yontem, string yol, object govde, HttpStatusCode beklenen = HttpStatusCode.OK)
    {
        var r = await c.SendAsync(new HttpRequestMessage(yontem, yol) { Content = JsonContent.Create(govde) }, Ct);
        var metin = await r.Content.ReadAsStringAsync(Ct);
        Assert.True(r.StatusCode == beklenen || beklenen == HttpStatusCode.OK && r.StatusCode == HttpStatusCode.Created, $"{r.StatusCode}: {metin}");
        return JsonDocument.Parse(metin).RootElement.Clone();
    }

    private static Task<JsonElement> Ekle(HttpClient c, object govde) => Yaz(c, HttpMethod.Post, "/api/islemler", govde);

    private static async Task<JsonElement> Oku(HttpClient c, int id) => await c.GetFromJsonAsync<JsonElement>($"/api/islemler/{id}", Ct);

    private static string? Tur(JsonElement e) => e.TryGetProperty("giderTuru", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;

    private static object Birlestir(object temel, string alan, object? deger)
    {
        var d = JsonSerializer.SerializeToElement(temel).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        d[alan] = deger;
        return d;
    }

    [Fact]
    public async Task Islem_turuyle_kaydedilir_ve_okunur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Birlestir(Govde("Pos komisyonu", 12.5m), "giderTuru", GiderTurleri.PosKomisyonu));
        Assert.Equal(GiderTurleri.PosKomisyonu, Tur(yeni));
        var okunan = await Oku(c, yeni.GetProperty("id").GetInt32());
        Assert.Equal(GiderTurleri.PosKomisyonu, Tur(okunan));
        var liste = await c.GetFromJsonAsync<JsonElement>("/api/islemler", Ct);
        Assert.Equal(GiderTurleri.PosKomisyonu, Tur(liste.EnumerateArray().Single()));
    }

    [Fact]
    public async Task Eski_istemci_turu_gondermezse_kayitli_tur_korunur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Birlestir(Govde("Banka masrafı", 10m), "giderTuru", GiderTurleri.BankaMasrafi));
        var id = yeni.GetProperty("id").GetInt32();
        var surum = yeni.GetProperty("surum").GetInt32();

        // Gövdede giderTuru alanı hiç yok (eski istemci), tutar değişik.
        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}", Birlestir(Govde("Banka masrafı", 99m), "surum", surum));

        Assert.Equal(GiderTurleri.BankaMasrafi, Tur(guncel));
        Assert.Equal(99m, guncel.GetProperty("tutarTl").GetDecimal());
        Assert.Equal(GiderTurleri.BankaMasrafi, Tur(await Oku(c, id)));
    }

    [Fact]
    public async Task Bos_dize_turu_bosaltir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Birlestir(Govde("Kargo", 10m), "giderTuru", GiderTurleri.KargoNakliye));
        var id = yeni.GetProperty("id").GetInt32();
        var govde = Birlestir(Birlestir(Govde("Kargo", 10m), "surum", yeni.GetProperty("surum").GetInt32()), "giderTuru", "");

        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}", govde);

        Assert.Null(Tur(guncel));
        Assert.Null(Tur(await Oku(c, id)));
    }

    [Theory]
    [InlineData("Uydurma")]
    [InlineData(GiderTurleri.KartOdemesi)]
    public async Task Listede_olmayan_ya_da_kaynak_turu_reddedilir(string tur)
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var r = await c.PostAsJsonAsync("/api/islemler", Birlestir(Govde("Tür denemesi", 5m), "giderTuru", tur), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var hatalar = (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.Equal("Gider türü listede yok.", hatalar.GetProperty("giderTuru")[0].GetString());
        Assert.Empty((await c.GetFromJsonAsync<JsonElement>("/api/islemler", Ct)).EnumerateArray());
    }

    [Fact]
    public async Task Turunu_degistir_gorunen_islemin_yalniz_turunu_degistirir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Govde("Düz gider", 40m));
        var id = yeni.GetProperty("id").GetInt32();

        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.Fatura, surum = yeni.GetProperty("surum").GetInt32() });

        Assert.Equal(GiderTurleri.Fatura, Tur(guncel));
        Assert.Equal(40m, guncel.GetProperty("tutarTl").GetDecimal());
        Assert.Equal(GiderTurleri.Fatura, Tur(await Oku(c, id)));
        // Değişiklik denetim izine düşer.
        var denetim = await c.GetStringAsync("/api/denetim", Ct);
        Assert.Contains("GiderTuru", denetim);
        // Listede olmayan tür 400, bilinmeyen işlem 404.
        var kotu = await c.PutAsJsonAsync($"/api/islemler/{id}/gider-turu", new { giderTuru = "Uydurma", surum = guncel.GetProperty("surum").GetInt32() }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, kotu.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PutAsJsonAsync("/api/islemler/9999/gider-turu", new { giderTuru = GiderTurleri.Fatura, surum = 0 }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Turunu_degistir_ekstreden_gelen_kayitta_calisir_tutar_degismez()
    {
        await using var f = new Fabrika();
        using var c = await Editor(f);
        var (islemId, ekstreKayitId) = await EkstredenGider(f, c);
        var once = await Oku(c, islemId);
        var rapor = $"/api/rapor/aylik?yil={Gun.Year}&ay={Gun.Month}";
        var raporOnce = await c.GetStringAsync(rapor, Ct);
        var kasaOnce = await c.GetStringAsync("/api/rapor/panel", Ct);

        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{islemId}/gider-turu", new { giderTuru = GiderTurleri.PosKomisyonu, surum = once.GetProperty("surum").GetInt32() });

        Assert.Equal(GiderTurleri.PosKomisyonu, Tur(guncel));
        var sonra = await Oku(c, islemId);
        Assert.Equal(GiderTurleri.PosKomisyonu, Tur(sonra));
        Assert.Equal(once.GetProperty("tutarTl").GetDecimal(), sonra.GetProperty("tutarTl").GetDecimal());
        Assert.Equal(once.GetProperty("kanal").GetString(), sonra.GetProperty("kanal").GetString());
        Assert.Equal(ekstreKayitId, sonra.GetProperty("ekstreKayitId").GetInt32());
        Assert.Equal(raporOnce, await c.GetStringAsync(rapor, Ct));
        Assert.Equal(kasaOnce, await c.GetStringAsync("/api/rapor/panel", Ct));
    }

    [Fact]
    public async Task Turunu_degistir_bagli_ekstre_kaydini_da_gunceller()
    {
        await using var f = new Fabrika();
        using var c = await Editor(f);
        var (islemId, ekstreKayitId) = await EkstredenGider(f, c);
        var surum = (await Oku(c, islemId)).GetProperty("surum").GetInt32();

        await Yaz(c, HttpMethod.Put, $"/api/islemler/{islemId}/gider-turu", new { giderTuru = GiderTurleri.BankaMasrafi, surum });

        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            Assert.Equal(GiderTurleri.BankaMasrafi, db.EkstreKayitlar.AsNoTracking().Single(k => k.Id == ekstreKayitId).GiderTuru);
            Assert.Equal(GiderTurleri.BankaMasrafi, db.Islemler.AsNoTracking().Single(i => i.Id == islemId).GiderTuru);
        }
        // Boş dize ikisini de temizler.
        surum = (await Oku(c, islemId)).GetProperty("surum").GetInt32();
        await Yaz(c, HttpMethod.Put, $"/api/islemler/{islemId}/gider-turu", new { giderTuru = "", surum });
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            Assert.Null(db.EkstreKayitlar.AsNoTracking().Single(k => k.Id == ekstreKayitId).GiderTuru);
            Assert.Null(db.Islemler.AsNoTracking().Single(i => i.Id == islemId).GiderTuru);
        }
    }

    [Fact]
    public async Task Turunu_degistir_aylik_gider_odemesinin_islemini_de_degistirir()
    {
        await using var f = AylikGiderTests.Fabrika();
        using var c = await AylikGiderTests.Editor(f);
        var sablon = await AylikGiderTests.Create(c, "Ozel", [new(1, 100m)]);
        var odenen = await AylikGiderTests.Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{sablon.Id}/ode", AylikGiderTests.Payment(sablon));
        var id = odenen.IslemId!.Value;
        var once = await Oku(c, id);

        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.KiraAidat, surum = once.GetProperty("surum").GetInt32() });

        Assert.Equal(GiderTurleri.KiraAidat, Tur(guncel));
        Assert.Equal(100m, guncel.GetProperty("tutarTl").GetDecimal());
        // Aylık gider ödemesinin tam düzenlemesi kapalı kalır.
        var duzenleme = await c.PutAsJsonAsync($"/api/islemler/{id}", Govde("Kira", 5m), Ct);
        Assert.NotEqual(HttpStatusCode.OK, duzenleme.StatusCode);
    }

    [Fact]
    public async Task Turunu_degistir_alis_odemesinin_islemini_degistirir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var alisYanit = await c.PostAsJsonAsync("/api/alis", new AlisYaz(0, Gun, "Deneme tedarikçi", null, [new("Mal", 100m, [new(1, 100m)])]), Ct);
        alisYanit.EnsureSuccessStatusCode();
        var alis = (await alisYanit.Content.ReadFromJsonAsync<AlisDto>(Ct))!;
        var odemeYanit = await c.PostAsJsonAsync($"/api/alis/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Gun, 40m), Ct);
        Assert.True(odemeYanit.IsSuccessStatusCode, await odemeYanit.Content.ReadAsStringAsync(Ct));
        var id = (await odemeYanit.Content.ReadFromJsonAsync<AlisDto>(Ct))!.Odemeler.Single().IslemId;
        var once = await Oku(c, id);

        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.KargoNakliye, surum = once.GetProperty("surum").GetInt32() });

        Assert.Equal(GiderTurleri.KargoNakliye, Tur(guncel));
        Assert.Equal(40m, guncel.GetProperty("tutarTl").GetDecimal());
        Assert.Equal(once.GetProperty("alisId").GetInt32(), (await Oku(c, id)).GetProperty("alisId").GetInt32());
    }

    [Theory]
    [InlineData("hesap")]
    [InlineData("kredi")]
    public async Task Turunu_degistir_eski_hesap_ve_kredi_bagli_islemde_calisir(string kaynak)
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Govde("Eski bağlı gider", 40m));
        var id = yeni.GetProperty("id").GetInt32();
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            // Bu iki kaynak artık yeni kayıt üretmez (eski veri); bağlı satır doğrudan tabloya eklenir.
            if (kaynak == "hesap")
            {
                var hesap = new HesapEntity { Ad = "Eski hesap", Tur = "Banka", AcilisTarihi = Gun };
                db.Hesaplar.Add(hesap);
                db.SaveChanges();
                db.HesapHareketler.Add(new HesapHareketEntity { HesapId = hesap.Id, KanalId = 1, Tarih = Gun, Tutar = -40m, Aciklama = "Eski bağ", IslemId = id });
            }
            else
            {
                var kredi = new KrediEntity { Ad = "Kredi", CekilenTutar = 1000m, CekimTarihi = Gun, TaksitSayisi = 2, AylikOdeme = 500m, OdemeGunu = 5, Kanal = "MEZAT", KanalId = 1 };
                db.Krediler.Add(kredi);
                db.SaveChanges();
                db.KrediTaksitOdemeler.Add(new KrediTaksitOdemeEntity { KrediId = kredi.Id, TaksitNo = 1, IslemId = id });
            }
            db.SaveChanges();
        }
        // Tam düzenleme kapalı: 409.
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"/api/islemler/{id}", Birlestir(Govde("Eski bağlı gider", 5m), "surum", 0), Ct)).StatusCode);

        var guncel = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.KrediMasrafi, surum = yeni.GetProperty("surum").GetInt32() });

        Assert.Equal(GiderTurleri.KrediMasrafi, Tur(guncel));
        Assert.Equal(40m, guncel.GetProperty("tutarTl").GetDecimal());
    }

    [Fact]
    public async Task Turunu_degistir_iptal_edilmis_ekstre_kaydini_degistirmez()
    {
        await using var f = new Fabrika();
        using var c = await Editor(f);
        var (islemId, iptalKayitId) = await EkstredenGider(f, c);
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            // İşleme iptal edilmiş bir ekstre kaydı bağlı kalmış gibi (IslemId tekil olduğundan aktif kayıt yoktur; yazma kurallarını aşmak için doğrudan SQL).
            db.Database.ExecuteSqlInterpolated($"UPDATE EkstreKayitlar SET Iptal = 1, GiderTuru = {GiderTurleri.Diger} WHERE Id = {iptalKayitId}");
        }
        var surum = (await Oku(c, islemId)).GetProperty("surum").GetInt32();

        await Yaz(c, HttpMethod.Put, $"/api/islemler/{islemId}/gider-turu", new { giderTuru = GiderTurleri.Fatura, surum });

        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            Assert.Equal(GiderTurleri.Fatura, db.Islemler.AsNoTracking().Single(i => i.Id == islemId).GiderTuru);
            Assert.Equal(GiderTurleri.Diger, db.EkstreKayitlar.AsNoTracking().Single(k => k.Id == iptalKayitId).GiderTuru);
        }
    }

    [Fact]
    public async Task Turunu_degistir_kilitli_ayda_reddedilir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var eskiAy = new DateOnly(Bugun.Year, Bugun.Month, 1).AddMonths(-1);
        var yeni = await Ekle(c, Birlestir(Govde("Kilitli gider", 70m, eskiAy.AddDays(3)), "giderTuru", GiderTurleri.Maas));
        var id = yeni.GetProperty("id").GetInt32();
        var durum = await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", Ct);
        (await c.PostAsJsonAsync("/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), durum!.Surum, eskiAy.Year, eskiAy.Month, "Ay tamamlandı"), Ct)).EnsureSuccessStatusCode();
        var rapor = $"/api/rapor/aylik?yil={eskiAy.Year}&ay={eskiAy.Month}";
        var donmus = await c.GetStringAsync(rapor, Ct);
        var surum = (await Oku(c, id)).GetProperty("surum").GetInt32();

        var r = await c.PutAsJsonAsync($"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.Fatura, surum }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("kilitli", await r.Content.ReadAsStringAsync(Ct));
        Assert.Equal(GiderTurleri.Maas, Tur(await Oku(c, id)));
        Assert.Equal(donmus, await c.GetStringAsync(rapor, Ct));
    }

    [Fact]
    public async Task Turunu_degistir_izleyiciye_kapali()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Govde("İzleyici denemesi", 5m));
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleme-sifre" }, Ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { sifre = "izleme-sifre" }, Ct)).EnsureSuccessStatusCode();

        var r = await izleyici.PutAsJsonAsync($"/api/islemler/{yeni.GetProperty("id").GetInt32()}/gider-turu", new { giderTuru = GiderTurleri.Fatura, surum = 0 }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Turunu_degistir_eski_surumle_409()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Govde("Sürüm denemesi", 5m));
        var id = yeni.GetProperty("id").GetInt32();
        var surum = yeni.GetProperty("surum").GetInt32();
        await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.Fatura, surum });

        var r = await c.PutAsJsonAsync($"/api/islemler/{id}/gider-turu", new { giderTuru = GiderTurleri.Maas, surum }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(GiderTurleri.Fatura, Tur(await Oku(c, id)));
    }

    [Fact]
    public async Task Turunu_degistir_ayni_istek_kimligiyle_tekrarlaninca_ayni_yaniti_verir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var yeni = await Ekle(c, Govde("Tekrar denemesi", 5m));
        var id = yeni.GetProperty("id").GetInt32();
        var govde = new { giderTuru = GiderTurleri.Fatura, surum = yeni.GetProperty("surum").GetInt32(), istekId = Guid.NewGuid() };

        var ilk = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", govde);
        var tekrar = await Yaz(c, HttpMethod.Put, $"/api/islemler/{id}/gider-turu", govde);

        Assert.Equal(GiderTurleri.Fatura, Tur(tekrar));
        Assert.Equal(ilk.GetProperty("surum").GetInt32(), tekrar.GetProperty("surum").GetInt32());
        // Aynı kimlik başka içerikle 409 alır.
        var baska = await c.PutAsJsonAsync($"/api/islemler/{id}/gider-turu", govde with { giderTuru = GiderTurleri.Maas }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, baska.StatusCode);
    }

    [Fact]
    public async Task Liste_ture_gore_suzer()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Ekle(c, Birlestir(Govde("Pos", 1m), "giderTuru", GiderTurleri.PosKomisyonu));
        await Ekle(c, Birlestir(Govde("Fatura", 2m), "giderTuru", GiderTurleri.Fatura));
        await Ekle(c, Govde("Türsüz", 3m));

        async Task<string[]> Cariler(string yol) =>
            (await c.GetFromJsonAsync<JsonElement>(yol, Ct)).EnumerateArray().Select(e => e.GetProperty("cari").GetString()!).OrderBy(x => x).ToArray();
        async Task<string[]> Sayfa(string yol) =>
            (await c.GetFromJsonAsync<JsonElement>(yol, Ct)).GetProperty("kayitlar").EnumerateArray().Select(e => e.GetProperty("cari").GetString()!).OrderBy(x => x).ToArray();

        Assert.Equal(["Pos"], await Cariler("/api/islemler?giderTuru=PosKomisyonu"));
        Assert.Equal(["Türsüz"], await Cariler("/api/islemler?giderTuru=Belirlenmemis"));
        Assert.Equal(3, (await Cariler("/api/islemler")).Length);
        Assert.Equal(["Pos"], await Sayfa("/api/islemler/sayfa?giderTuru=PosKomisyonu"));
        Assert.Equal(["Türsüz"], await Sayfa("/api/islemler/sayfa?giderTuru=Belirlenmemis"));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/islemler?giderTuru=Uydurma", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/islemler/sayfa?giderTuru=Uydurma", Ct)).StatusCode);
    }

    [Fact]
    public async Task Disari_aktarmada_gider_turu_sutunu_var()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Ekle(c, Birlestir(Govde("Pos", 1m), "giderTuru", GiderTurleri.PosKomisyonu));
        await Ekle(c, Govde("Türsüz", 3m));

        var csv = await c.GetStringAsync($"/api/disari-aktar?baslangic={Gun:yyyy-MM-dd}&bitis={Bugun:yyyy-MM-dd}&bicim=csv", Ct);

        Assert.Contains("Gider türü", csv.Split('\n')[0]);
        Assert.Contains(GiderTuruListesi.Ad(GiderTurleri.PosKomisyonu), csv);
        Assert.Contains(GiderTuruListesi.Ad(null), csv);
    }

    // ---- ekstre kurulumu (EkstreHafizaTests ile aynı yol) ----

    private static async Task<(int IslemId, int EkstreKayitId)> EkstredenGider(Fabrika f, HttpClient c)
    {
        f.Pdf.Metin = $"Para Birimi: TL\n{Gun:dd.MM.yyyy} POS HESAP KESINTISI 25,00";
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Banka"), "kaynak" }, { new StringContent("Akbank"), "banka" }, { new StringContent("Ana hesap"), "hesapAdi" },
            { new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7 " + Guid.NewGuid())), "dosya", "ekstre.pdf" },
        };
        var y = await c.PostAsync("/api/ekstre-aktar/yukle", form, Ct);
        Assert.True(y.IsSuccessStatusCode, await y.Content.ReadAsStringAsync(Ct));
        var belge = (await y.Content.ReadFromJsonAsync<EkstreBelgeDto>(Ct))!;
        var s = belge.Satirlar.Single();
        var istek = new EkstreKaydetYaz(Guid.NewGuid(), belge.Surum,
            [new(s.No, s.Tarih!.Value, s.Aciklama, s.Tutar!.Value, EkstreIslemTurleri.Gider, DagilimBicimleri.Genel, [])]);
        var onizleme = await c.PostAsJsonAsync($"/api/ekstre-aktar/{belge.Id}/onizleme", istek, Ct);
        Assert.True(onizleme.IsSuccessStatusCode, await onizleme.Content.ReadAsStringAsync(Ct));
        var ozet = (await onizleme.Content.ReadFromJsonAsync<EkstreOnizlemeDto>(Ct))!.OnizlemeOzeti;
        var k = await c.PostAsJsonAsync($"/api/ekstre-aktar/{belge.Id}/kaydet", istek with { OnizlemeOzeti = ozet, TekrarOnay = true }, Ct);
        Assert.True(k.IsSuccessStatusCode, await k.Content.ReadAsStringAsync(Ct));
        var kayit = (await k.Content.ReadFromJsonAsync<EkstreBelgeDto>(Ct))!.Kayitlar.Single(x => !x.Iptal);
        return (kayit.IslemId!.Value, kayit.Id);
    }
}
