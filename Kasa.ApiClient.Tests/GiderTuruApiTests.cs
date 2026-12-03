using System.Net;
using System.Text.Json;

namespace Kasa.ApiClient.Tests;

/// <summary>Gider türü uçlarının istek biçimi ve yanıt eşlemesi (docs/specs/2026-12-02-gider-turleri.md "API").</summary>
public class GiderTuruApiTests
{
    private static (KasaApiClient c, SahteHandler h) Kur()
    {
        var h = new SahteHandler();
        var http = new HttpClient(h) { BaseAddress = new Uri("https://ornek.test/") };
        return (new KasaApiClient(http, new BellekTokenStore()), h);
    }

    private const string IslemYaniti = """{"id":4,"tarih":"2026-03-05","cari":"K","tutarTl":5.0,"kanal":"MEZAT","tip":"Cari","not":null,"surum":2,"giderTuru":"Maas"}""";

    [Fact]
    public async Task Islem_gider_turunu_acikca_gonderir_ve_okur()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.Created, IslemYaniti);
        var kayit = await c.IslemOlusturAsync(new IslemYaz(new DateOnly(2026, 3, 5), "K", 5m, "MEZAT", GiderTipi.Cari, null, GiderTuru: ""));
        using (var doc = JsonDocument.Parse(h.SonGovde!))
            Assert.Equal("", doc.RootElement.GetProperty("giderTuru").GetString());
        Assert.Equal("Maas", kayit.GiderTuru);

        // Alan verilmezse null gider: sunucu eski istemci gibi kayıtlı türü korur.
        h.Kuyrukla(HttpStatusCode.OK, IslemYaniti);
        await c.IslemGuncelleAsync(4, new IslemYaz(new DateOnly(2026, 3, 5), "K", 5m, "MEZAT", GiderTipi.Cari, null, Surum: 2));
        using (var doc = JsonDocument.Parse(h.SonGovde!))
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("giderTuru").ValueKind);
    }

    [Fact]
    public async Task Gider_turunu_degistir_put_gonderir_ve_yaniti_esler()
    {
        var (c, h) = Kur();
        var istekId = Guid.NewGuid();
        h.Kuyrukla(HttpStatusCode.OK, IslemYaniti);

        var sonuc = await c.GiderTuruDegistirAsync(4, new GiderTuruYaz("Maas", 1, istekId), TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Put, h.SonIstek!.Method);
        Assert.EndsWith("/api/islemler/4/gider-turu", h.SonIstek.RequestUri!.AbsolutePath);
        using var doc = JsonDocument.Parse(h.SonGovde!);
        Assert.Equal(("Maas", 1, istekId), (doc.RootElement.GetProperty("giderTuru").GetString(), doc.RootElement.GetProperty("surum").GetInt32(), doc.RootElement.GetProperty("istekId").GetGuid()));
        Assert.Equal(("Maas", 2), (sonuc.GiderTuru, sonuc.Surum));
    }

    [Fact]
    public async Task Gider_turunu_degistir_cakismayi_sunucu_iletisiyle_bildirir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.Conflict, """{"hata":"Gider başka yerde değişti."}""");
        var hata = await Assert.ThrowsAsync<KasaApiException>(() => c.GiderTuruDegistirAsync(4, new GiderTuruYaz("Maas", 1), TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Conflict, hata.DurumKodu);
        Assert.Equal("Gider başka yerde değişti.", hata.Message);
    }

    [Fact]
    public async Task Liste_ve_sayfa_tur_suzgecini_sorguya_koyar()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, "[]");
        await c.IslemlerAsync(giderTuru: "PosKomisyonu");
        Assert.Contains("giderTuru=PosKomisyonu", h.SonIstek!.RequestUri!.Query);

        h.Kuyrukla(HttpStatusCode.OK, """{"kayitlar":[],"sonrakiImlec":null,"devamVar":false}""");
        await c.IslemlerSayfasiAsync(giderTuru: "Belirlenmemis", ct: TestContext.Current.CancellationToken);
        Assert.EndsWith("/api/islemler/sayfa", h.SonIstek!.RequestUri!.AbsolutePath);
        Assert.Contains("giderTuru=Belirlenmemis", h.SonIstek.RequestUri.Query);

        h.Kuyrukla(HttpStatusCode.OK, "[]");
        await c.IslemlerAsync();
        Assert.DoesNotContain("giderTuru", h.SonIstek!.RequestUri!.Query);
    }

    [Fact]
    public async Task Gider_turleri_raporu_yil_ay_ister_ve_alanlari_esler()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            {"yil":2026,"ay":4,"satirlar":[{"tur":"PosKomisyonu","ad":"POS komisyonu (BSMV dahil)","kanallar":[{"kanal":"MEZAT","tutar":40.0}],"ortak":5.0,"genel":0,"dagilimBekleyen":0,"toplam":45.0},
              {"tur":null,"ad":"Türü belirlenmemiş","kanallar":[{"kanal":"MEZAT","tutar":1.5}],"ortak":0,"genel":0,"dagilimBekleyen":0,"toplam":1.5}],
             "pos":{"toplam":{"brutKartSatisi":1000,"posKomisyonu":18.5,"oran":0.0185},"web":{"brutKartSatisi":0,"posKomisyonu":0,"oran":null},"magaza":{"brutKartSatisi":0,"posKomisyonu":0,"oran":null}},
             "uyari":"Dondurulmuş rapordan farklı."}
            """);

        var r = await c.GiderTurleriAsync(2026, 4, TestContext.Current.CancellationToken);

        Assert.EndsWith("/api/rapor/gider-turleri", h.SonIstek!.RequestUri!.AbsolutePath);
        Assert.Equal("yil=2026&ay=4", h.SonIstek.RequestUri.Query.TrimStart('?'));
        Assert.Equal(2, r.Satirlar.Count);
        Assert.Equal(("PosKomisyonu", 45m, 5m), (r.Satirlar[0].Tur, r.Satirlar[0].Toplam, r.Satirlar[0].Ortak));
        Assert.Equal(("MEZAT", 40m), (r.Satirlar[0].Kanallar[0].Kanal, r.Satirlar[0].Kanallar[0].Tutar));
        Assert.Null(r.Satirlar[1].Tur);
        Assert.Equal((1000m, 18.5m, 0.0185m), (r.Pos.Toplam.BrutKartSatisi, r.Pos.Toplam.PosKomisyonu, r.Pos.Toplam.Oran));
        Assert.Null(r.Pos.Web.Oran);
        Assert.Equal("Dondurulmuş rapordan farklı.", r.Uyari);
    }

    [Fact]
    public async Task Ekstre_ve_kural_gider_turunu_tasir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            [{"satirNo":1,"durum":"Oneri","kuralAdlari":["K"],"islemTuru":"Gider","dagilimTuru":"Genel","kanalIds":[],"aciklama":"a",
              "giderTuru":"PosKomisyonu","giderTuruKaynagi":"Hafiza","hafiza":{"anahtar":"x","adet":2,"sonTarih":"2026-03-05","krediKartiId":null,"aciklama":null,"giderTuru":"PosKomisyonu"}}]
            """);

        var oneri = Assert.Single(await c.EkstreOnerilerAsync(7));

        Assert.Equal(("PosKomisyonu", "Hafiza", "PosKomisyonu"), (oneri.GiderTuru, oneri.GiderTuruKaynagi, oneri.Hafiza!.GiderTuru));
    }
}
