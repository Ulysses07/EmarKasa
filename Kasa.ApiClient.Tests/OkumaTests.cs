using System.Net;

namespace Kasa.ApiClient.Tests;

public class OkumaTests
{
    private static (KasaApiClient c, SahteHandler h) Kur()
    {
        var h = new SahteHandler();
        var http = new HttpClient(h) { BaseAddress = new Uri("https://ornek.test/") };
        return (new KasaApiClient(http, new BellekTokenStore()), h);
    }

    [Fact]
    public async Task Eski_yinelenen_gelir_bayragi_satirlari_ve_buyuk_kucuk_harfi_korur()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            [{"id":10,"donemStart":"2026-03-02","kanal":"MEZAT","tutarTl":100.01,"kanalId":2,"eskiYinelenenGrup":true},
             {"id":11,"donemStart":"2026-03-02","kanal":"mezat","tutarTl":20.02,"kanalId":2,"eskiYinelenenGrup":true},
             {"id":12,"donemStart":"2026-03-02","kanal":"TOPTAN","tutarTl":5.03}]
            """);

        var satirlar = await c.GelenlerAsync(new(2026, 3, 2));

        Assert.Equal(3, satirlar.Count);
        Assert.Equal(new[] { 10, 11, 12 }, satirlar.Select(g => g.Id));
        Assert.Equal("MEZAT", satirlar[0].Kanal);
        Assert.Equal("mezat", satirlar[1].Kanal);
        Assert.True(satirlar[0].EskiYinelenenGrup);
        Assert.True(satirlar[1].EskiYinelenenGrup);
        Assert.Equal(2, satirlar[0].KanalId);
        Assert.Equal(100.01m, satirlar[0].TutarTl);
        Assert.Equal(20.02m, satirlar[1].TutarTl);
        Assert.False(satirlar[2].EskiYinelenenGrup);
        Assert.Null(satirlar[2].KanalId);
    }

    [Fact]
    public async Task Web_pos_ayi_yil_ve_ay_sorgusuyla_okunur_gelir_web_pos_alani_gelir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            {"yil":2026,"ay":12,"toplam":2000000.0,"girilenDonem":3,"donemSayisi":5,
             "kanallar":[{"kanalId":1,"kanal":"TOPTAN","webPosTutarTl":1500000.0},{"kanalId":2,"kanal":"MEZAT","webPosTutarTl":500000.0}]}
            """);

        var ay = await c.WebPosAyAsync(2026, 12);

        Assert.Equal("/api/gelenler/webpos", h.SonIstek!.RequestUri!.AbsolutePath);
        Assert.Equal("?yil=2026&ay=12", h.SonIstek.RequestUri.Query);
        Assert.Equal((2026, 12, 2000000m, 3, 5), (ay.Yil, ay.Ay, ay.Toplam, ay.GirilenDonem, ay.DonemSayisi));
        Assert.Equal([(1, "TOPTAN", 1500000m), (2, "MEZAT", 500000m)], ay.Kanallar.Select(k => (k.KanalId, k.Kanal, k.WebPosTutarTl)));

        h.Kuyrukla(HttpStatusCode.OK, """[{"id":1,"donemStart":"2026-12-07","kanal":"TOPTAN","tutarTl":10.0,"webPosTutarTl":4.5}]""");
        Assert.Equal(4.5m, (await c.GelenlerAsync())[0].WebPosTutarTl);
    }

    [Fact]
    public async Task Haftalik_donem_ve_kanallar_eslenir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            [{"donem":{"start":"2026-03-02","end":"2026-03-08","yil":2026,"ay":3},
              "kanallar":[{"kanal":"MEZAT","gelen":500.0,"giden":200.0,"sonuc":300.0,"devir":100.0}],
              "toplamGelen":500.0,"toplamGiden":200.0,"kasaSonucu":300.0,"kasaDevir":1000.0}]
        """);
        var liste = await c.HaftalikAsync(TestContext.Current.CancellationToken);
        Assert.Single(liste);
        Assert.Equal(new DateOnly(2026, 3, 2), liste[0].Donem.Start);
        Assert.Equal(3, liste[0].Donem.Ay);
        Assert.Equal("MEZAT", liste[0].Kanallar[0].Kanal);
        Assert.Equal(300.0m, liste[0].Kanallar[0].Sonuc);
        Assert.Equal(1000.0m, liste[0].KasaDevir);
        Assert.EndsWith("/api/rapor/haftalik", h.SonIstek!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Aylik_yil_ay_query_gonderir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """{"yil":2026,"ay":4,"kanallar":[{"kanal":"MEZAT","gelen":1.0,"cariGiden":2.0,"sabitGider":3.0,"krediKarti":4.0,"ortakPay":5.0,"aySonucu":6.0}]}""");
        var r = await c.AylikAsync(2026, 4);
        Assert.Equal(2026, r.Yil);
        Assert.Equal(4, r.Ay);
        Assert.Equal(4.0m, r.Kanallar[0].KrediKarti);
        var uri = h.SonIstek!.RequestUri!;
        Assert.Contains("yil=2026", uri.Query);
        Assert.Contains("ay=4", uri.Query);
    }

    [Fact]
    public async Task Donemler_eslenir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """[{"start":"2026-03-02","end":"2026-03-08","yil":2026,"ay":3}]""");
        var liste = await c.DonemlerAsync();
        Assert.Equal(new DateOnly(2026, 3, 2), liste[0].Start);
        Assert.Equal(new DateOnly(2026, 3, 8), liste[0].End);
        Assert.EndsWith("/api/donemler", h.SonIstek!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task KrediKartlari_liste_ve_dateonly_eslenir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            [{"id":1,"ad":"Bonus","kesimTarihi":"2026-03-01","sonOdemeTarihi":"2026-03-15","limit":50000.0,"borc":12345.67}]
        """);
        var liste = await c.KrediKartlariAsync();
        Assert.Equal("Bonus", liste[0].Ad);
        Assert.Equal(new DateOnly(2026, 3, 1), liste[0].KesimTarihi);
        Assert.Equal(new DateOnly(2026, 3, 15), liste[0].SonOdemeTarihi);
        Assert.Equal(12345.67m, liste[0].Borc);
        Assert.EndsWith("/api/kredikartlari", h.SonIstek!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Islemler_tip_stringi_enuma_eslenir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            [{"id":1,"tarih":"2026-03-05","cari":"K.K","tutarTl":10000.0,"kanal":"MEZAT","tip":"KrediKarti","not":null}]
        """);
        var liste = await c.IslemlerAsync();
        Assert.Equal(GiderTipi.KrediKarti, liste[0].Tip);
        Assert.Equal(new DateOnly(2026, 3, 5), liste[0].Tarih);
        Assert.Equal("api/islemler", h.SonIstek!.RequestUri!.AbsolutePath.TrimStart('/'));
        Assert.Equal("", h.SonIstek.RequestUri!.Query);
    }

    [Fact]
    public async Task Islemler_filtreleri_query_stringe_yazar()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, "[]");
        await c.IslemlerAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), "MEZAT", "K.K");
        var q = h.SonIstek!.RequestUri!.Query;
        Assert.Contains("baslangic=2026-03-01", q);
        Assert.Contains("bitis=2026-03-31", q);
        Assert.Contains("kanal=MEZAT", q);
        Assert.Contains("cari=K.K", q);
    }

    [Fact]
    public async Task Islem_sayfasi_filtreleri_ve_imleci_gonderip_sonraki_sayfayi_esler()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            {"kayitlar":[{"id":7,"tarih":"2026-03-05","cari":"K.K","tutarTl":100,"kanal":"MEZAT","tip":"KrediKarti","not":null}],
             "sonrakiImlec":"20260305-7","devamVar":true}
            """);

        var sayfa = await c.IslemlerSayfasiAsync(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), "MEZAT", "K.K", "20260306-8", 50,
            TestContext.Current.CancellationToken);

        Assert.Equal(7, Assert.Single(sayfa.Kayitlar).Id);
        Assert.True(sayfa.DevamVar);
        Assert.Equal("20260305-7", sayfa.SonrakiImlec);
        var uri = h.SonIstek!.RequestUri!;
        Assert.EndsWith("/api/islemler/sayfa", uri.AbsolutePath);
        Assert.Contains("baslangic=2026-03-01", uri.Query);
        Assert.Contains("bitis=2026-03-31", uri.Query);
        Assert.Contains("kanal=MEZAT", uri.Query);
        Assert.Contains("cari=K.K", uri.Query);
        Assert.Contains("imlec=20260306-8", uri.Query);
        Assert.Contains("limit=50", uri.Query);
    }

    [Fact]
    public async Task Eski_sunucuda_sayfa_yolu_yoksa_tam_listeyle_ekran_calisir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.NotFound, "{}");
        h.Kuyrukla(HttpStatusCode.OK, """
            [{"id":1,"tarih":"2026-03-05","cari":"Eski","tutarTl":10,"kanal":"MEZAT","tip":"Cari","not":null}]
            """);

        var sayfa = await c.IslemlerSayfasiAsync(ct: TestContext.Current.CancellationToken);

        Assert.Equal(1, Assert.Single(sayfa.Kayitlar).Id);
        Assert.False(sayfa.DevamVar);
        Assert.Null(sayfa.SonrakiImlec);
        Assert.Equal("/api/islemler", h.SonIstek!.RequestUri!.AbsolutePath);
    }



    [Fact]
    public async Task Ayarlar_eslenir()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            {"takipBaslangic":"2026-01-01","kasaAcilisDevri":85000.0,"izleyiciSifreVarMi":true}
        """);
        var a = await c.AyarlarAsync();
        Assert.Equal(new DateOnly(2026, 1, 1), a.TakipBaslangic);
        Assert.Equal(85000.0m, a.KasaAcilisDevri);
        Assert.True(a.IzleyiciSifreVarMi);
        // Eski sunucu uyarı alanlarını göndermez: kısa şifre işareti yok, vekil uyarısı yok.
        Assert.False(a.IzleyiciSifreKisa);
        Assert.Null(a.VekilUyarisi);
        Assert.EndsWith("/api/ayarlar", h.SonIstek!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Ayarlar_izleyici_sifresi_ve_vekil_uyarilarini_esler()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            {"takipBaslangic":"2026-01-01","kasaAcilisDevri":0,"izleyiciSifreVarMi":true,"izleyiciSifreKisa":true,"vekilUyarisi":"Vekil ayarı hatalı."}
        """);
        var a = await c.AyarlarAsync();
        Assert.True(a.IzleyiciSifreKisa);
        Assert.Equal("Vekil ayarı hatalı.", a.VekilUyarisi);
    }

    [Fact]
    public async Task KrediKartlari_ekstreBorc_alanini_cozer()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """[{"id":1,"ad":"A","kesimTarihi":"2026-07-15","sonOdemeTarihi":"2026-07-22","limit":100000.0,"borc":1000.0,"guncelBorc":1800.0,"acilisBorc":1000.0,"harcamaToplam":800.0,"odemeToplam":0.0,"ekstreBorc":1500.0}]""");
        var liste = await c.KrediKartlariAsync();
        Assert.Equal(1500m, liste.Single().EkstreBorc);
    }

    [Fact]
    public async Task Hafta_ayrintisi_tarihi_query_gonderir_ve_alanlari_esler()
    {
        var (c, h) = Kur();
        h.Kuyrukla(HttpStatusCode.OK, """
            {"baslangic":"2026-12-01","bitis":"2026-12-06","durum":"BuHafta","kanallar":["MEZAT","PERAKENDE"],
             "ozet":{"kanallar":[{"kanal":"MEZAT","gelen":5.0,"giden":2.0,"sonuc":3.0,"devir":1.0}],"toplamGelen":5.0,"toplamGiden":2.0,"kasaSonucu":3.0,"kasaDevir":1.0},
             "odenenler":[{"tarih":"2026-12-02","aciklama":"Deneme","kaynak":"Gider","giderTuru":"KargoNakliye","otomatik":false,"gecikmis":false,"not":null,
               "kanallar":[{"kanal":"MEZAT","tutar":1.5},{"kanal":"PERAKENDE","tutar":0.0}],"kanalDisi":0.5,"toplam":2.0}],
             "odenecekler":[],
             "toplamlar":{"odenen":[{"kanal":"MEZAT","tutar":1.5}],"odenenKanalDisi":0.5,"odenecek":[],"odenecekKanalDisi":0.0},
             "tahmin":{"kanallar":[{"kanal":"MEZAT","tutar":9.0}],"kanalDisi":0.0,"genelKasa":9.0},
             "uyari":"Ödenecekler eksik olabilir: deneme."}
        """);
        var r = await c.HaftaAyrintisiAsync(new DateOnly(2026, 12, 3), TestContext.Current.CancellationToken);
        Assert.Equal("/api/rapor/hafta", h.SonIstek!.RequestUri!.AbsolutePath);
        Assert.Contains("tarih=2026-12-03", h.SonIstek.RequestUri.Query);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 6), "BuHafta"), (r.Baslangic, r.Bitis, r.Durum));
        Assert.Equal(["MEZAT", "PERAKENDE"], r.Kanallar);
        Assert.Equal(1.0m, r.Ozet!.Kanallar[0].Devir);
        var kalem = Assert.Single(r.Odenenler);
        Assert.Equal(("KargoNakliye", 2.0m, 0.5m), (kalem.GiderTuru, kalem.Toplam, kalem.KanalDisi));
        Assert.Equal(1.5m, kalem.Kanallar[0].Tutar);
        Assert.Equal(0.5m, r.Toplamlar.OdenenKanalDisi);
        Assert.Equal(9.0m, r.Tahmin!.GenelKasa);
        Assert.Equal("Ödenecekler eksik olabilir: deneme.", r.Uyari);
    }
}
