using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Kredi kartı silme (docs/specs/2026-11-30-kredi-karti-silme.md): yanlış girilen takipteki kart gerekçeyle silinir; kart, takip
/// kaydı, açılış borcu, ekstreler ve iptal edilmiş hareketler (taksit, iade hesabı, avans dağıtımı dahil) kalkar, denetim kaydında
/// iz kalır, karta ait bildirimler iptal olur. Etkin kayıt (ödeme, kart hareketi, kartla gider, kartla alış ödemesi) varsa 409 ve
/// önce ne yapılacağını söyleyen ileti; eski sürüm ve ekstre aktarım geçmişi (kullanıcının kaldıramadığı bağlar) silmeyi engeller.
/// Kilitli aya düşen kart silinemez; sürüm ve istek kimliği korunur; izleyici silemez.
/// Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026, açılış kasası 1.000.
/// </summary>
public class KrediKartiSilmeTests
{
    private const string Yol = "/api/takip/kartlar";
    private static DateOnly Old => Month.AddMonths(-1);

    private static async Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, int id, KartSilYaz govde)
    {
        using var istek = new HttpRequestMessage(HttpMethod.Delete, $"{Yol}/{id}") { Content = JsonContent.Create(govde) };
        using var yanit = await c.SendAsync(istek, TestContext.Current.CancellationToken);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static Task<(HttpStatusCode Durum, string Govde)> Sil(HttpClient c, KartTakipDto kart, string gerekce = "Yanlış kart açıldı") =>
        Sil(c, kart.Id, new KartSilYaz(Guid.NewGuid(), kart.Surum, gerekce));

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    /// <summary>Temmuz başında açılan takipli kart; açılış borcu varsa iki kanala %60 / %40 bölünür.</summary>
    private static Task<KartTakipDto> Kart(HttpClient c, string ad = "Yanlış kart", decimal acilisBorc = 0m, DateOnly? acilis = null, int kesimGunu = 5) =>
        Post<KartTakipDto>(c, Yol, new KartTakipYaz(Guid.NewGuid(), 0, ad, 10_000m, kesimGunu, 15, acilis ?? Month.AddMonths(-2), acilisBorc,
            acilisBorc == 0 ? [] : [new(1, acilisBorc * .6m), new(2, acilisBorc * .4m)]));

    private static Task<KartTakipDto> Harcama(HttpClient c, KartTakipDto kart, decimal tutar, int? kaynak = null) =>
        Post<KartTakipDto>(c, $"{Yol}/{kart.Id}/harcamalar", new KartHarcamaYaz(Guid.NewGuid(), kart.Surum, Today, kaynak is null ? "Malzeme" : "İade", tutar, 1, null,
            kaynak is null ? [new(1, tutar)] : [], kaynak));

    private static Task<KartTakipDto> Odeme(HttpClient c, KartTakipDto kart, decimal tutar, DateOnly? tarih = null) =>
        Post<KartTakipDto>(c, $"{Yol}/{kart.Id}/odemeler", new KartTakipOdemeYaz(Guid.NewGuid(), kart.Surum, tarih ?? Today, tutar));

    private static Task<KartTakipDto> HarcamaIptal(HttpClient c, KartTakipDto kart, int harcamaId) =>
        Post<KartTakipDto>(c, $"{Yol}/{kart.Id}/harcamalar/{harcamaId}/iptal", new TakipIptalYaz(Guid.NewGuid(), kart.Surum, "Yanlış hareket"));

    private static Task<KartTakipDto> OdemeIptal(HttpClient c, KartTakipDto kart, int odemeId) =>
        Post<KartTakipDto>(c, $"{Yol}/{kart.Id}/odemeler/{odemeId}/iptal", new TakipIptalYaz(Guid.NewGuid(), kart.Surum, "Yanlış ödeme"));

    private static async Task<KartTakipDto> Guncel(HttpClient c, int id) =>
        (await c.GetFromJsonAsync<KartTakipDto>($"{Yol}/{id}", TestContext.Current.CancellationToken))!;

    private static async Task<List<int>> KartKimlikleri(HttpClient c) =>
        (await c.GetFromJsonAsync<List<KartTakipDto>>(Yol, TestContext.Current.CancellationToken))!.Select(k => k.Id).ToList();

    private static void KanallarAyni(PanelDto beklenen, PanelDto gercek)
    {
        Assert.Equal(beklenen.GuncelKasa, gercek.GuncelKasa);
        Assert.Equal(beklenen.Kanallar.Select(k => (k.Kanal, k.Bakiye)), gercek.Kanallar.Select(k => (k.Kanal, k.Bakiye)));
    }

    private static async Task<AyKilidiDto> AyiKapat(HttpClient c, DateOnly ay, bool ac = false)
    {
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        return await Post<AyKilidiDto>(c, ac ? "/api/ay-kilidi/ac" : "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, ay.Year, ay.Month, ac ? "Düzeltme" : "Ay tamamlandı"));
    }

    [Fact]
    public async Task Iptal_edilmis_hareketleriyle_kart_silinir_kasa_ve_kanallar_degismez_denetimde_iz_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kalan = await Harcama(c, await Kart(c, "Doğru kart"), 80m);
        var once = await Panel(c);
        var kart = await Kart(c, acilisBorc: 500m);
        // Açılış borcu ödenene kadar kasayı etkilemez.
        KanallarAyni(once, await Panel(c));
        kart = await Harcama(c, kart, 300m);
        var kaynak = kart.Harcamalar.Single(h => h.Tutar == 300m);
        kart = await Odeme(c, kart, 50m);
        Assert.Equal(once.GuncelKasa - 50m, (await Panel(c)).GuncelKasa);
        kart = await OdemeIptal(c, kart, Assert.Single(kart.Odemeler).Id);
        kart = await Harcama(c, kart, -100m, kaynak.Id);
        kart = await HarcamaIptal(c, kart, kart.Harcamalar.Single(h => h.Tutar < 0).Id);
        kart = await HarcamaIptal(c, kart, kaynak.Id);
        KanallarAyni(once, await Panel(c));
        var harcamalar = kart.Harcamalar.Select(h => h.Id).ToList();

        var (durum, govde) = await Sil(c, kart);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        KanallarAyni(once, await Panel(c));
        Assert.Equal([kalan.Id], await KartKimlikleri(c));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"{Yol}/{kart.Id}", ct)).StatusCode);
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        Assert.False(db.KrediKartlari.Any(k => k.Id == kart.Id));
        Assert.False(db.TakipKartlar.Any(t => t.KrediKartiId == kart.Id));
        Assert.False(db.TakipHarcamalar.Any(h => h.KrediKartiId == kart.Id));
        Assert.False(db.TakipKartTaksitler.Any(t => harcamalar.Contains(t.HarcamaId)));
        Assert.False(db.TakipIadeHesaplari.Any(x => harcamalar.Contains(x.HarcamaId)));
        Assert.False(db.TakipKartOdemeler.Any(o => o.KrediKartiId == kart.Id));
        Assert.False(db.TakipEkstreler.Any(e => e.KrediKartiId == kart.Id));
        Assert.True(db.TakipHarcamalar.Any(h => h.KrediKartiId == kalan.Id && !h.Iptal));
        Assert.True(db.TakipEkstreler.Any(e => e.KrediKartiId == kalan.Id));
        var iz = db.DenetimOlaylari.Where(o => o.Tur == "Sil" && o.Varlik == "KrediKarti" && o.VarlikId == kart.Id.ToString()).ToList();
        Assert.Equal("Yanlış kart açıldı", Assert.Single(iz).Gerekce);
    }

    /// <summary>Ödemesi olan kart: önce ödeme iptal edilir (kasa geri döner), sonra kart açılış borcuyla birlikte silinir.</summary>
    [Fact]
    public async Task Odemeli_kart_odemesi_iptal_edilince_silinir_kasa_karttan_onceki_degere_doner()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var kart = await Odeme(c, await Kart(c, acilisBorc: 200m), 120m);
        Assert.Equal(once.GuncelKasa - 120m, (await Panel(c)).GuncelKasa);

        var (durum, govde) = await Sil(c, kart);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Kart silinemez; önce 1 ödemeyi Ödemeler sekmesinden gerekçeyle iptal edin.", Hata(govde));
        Assert.Contains(kart.Id, await KartKimlikleri(c));

        kart = await OdemeIptal(c, kart, Assert.Single(kart.Odemeler).Id);
        (durum, govde) = await Sil(c, kart);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        KanallarAyni(once, await Panel(c));
        Assert.Empty(await KartKimlikleri(c));
    }

    [Fact]
    public async Task Etkin_kart_hareketi_ve_odeme_silmeyi_engeller_ileti_once_yapilacaklari_sayar()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Harcama(c, await Kart(c), 300m);
        kart = await Harcama(c, kart, -50m, kart.Harcamalar.Single().Id);
        kart = await Odeme(c, kart, 40m);
        var kasa = await Panel(c);

        var (durum, govde) = await Sil(c, kart);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Kart silinemez; önce 1 ödemeyi Ödemeler sekmesinden gerekçeyle iptal edin; 2 kart hareketini Harcamalar sekmesinden gerekçeyle iptal edin.", Hata(govde));
        KanallarAyni(kasa, await Panel(c));
        var guncel = await Guncel(c, kart.Id);
        Assert.Equal((2, 1), (guncel.Harcamalar.Count(h => !h.Iptal), guncel.Odemeler.Count(o => !o.Iptal)));
    }

    [Fact]
    public async Task Kartla_girilen_gider_Islemlerden_silinince_kart_silinir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var kart = await Kart(c);
        var gider = await Post<IslemEntity>(c, "/api/islemler", new IslemYazDto(Today, "Kartla gider", 75m, "MEZAT", GiderTipi.KrediKarti, KrediKartiId: kart.Id));
        kart = await Guncel(c, kart.Id);

        var (durum, govde) = await Sil(c, kart);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal($"Kart silinemez; önce 1 gideri (Gider #{gider.Id}) İşlemler ekranından silin.", Hata(govde));

        Assert.Equal(HttpStatusCode.NoContent, (await c.SilIslemAsync(gider.Id, ct)).StatusCode);
        (durum, govde) = await Sil(c, await Guncel(c, kart.Id));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        KanallarAyni(once, await Panel(c));
    }

    [Fact]
    public async Task Kartla_yapilan_alis_odemesi_iptal_edilince_kart_silinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var kart = await Kart(c);
        var alis = await Post<AlisDto>(c, "/api/alis", new AlisYaz(0, Month, "Tedarikçi", null, [new("Mal", 100m, [new(1, 100m)])]));
        alis = await Post<AlisDto>(c, $"/api/alis/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Today, 100m, kart.Id));
        kart = await Guncel(c, kart.Id);

        var (durum, govde) = await Sil(c, kart);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal($"Kart silinemez; önce 1 alış ödemesini (Alış #{alis.Id}) Alışlar ekranından iptal edin.", Hata(govde));

        await Post<AlisDto>(c, $"/api/alis/{alis.Id}/odemeler/{Assert.Single(alis.Odemeler).Id}/iptal", new AlisOdemeIptal(alis.Surum, Guid.NewGuid(), "Başka kartla ödendi"));
        (durum, govde) = await Sil(c, await Guncel(c, kart.Id));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        KanallarAyni(once, await Panel(c));
    }

    /// <summary>Sahibi kararı bekleyen bağ: PDF İçe Aktarma belgesi ve satırları karta bağlı kalır (iptal edilse de); belge geçmişi
    /// korunur, kart silinmez.</summary>
    [Fact]
    public async Task Ekstre_aktarim_gecmisi_olan_kart_satir_iptal_edilse_de_silinmez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Kart(c);
        int belgeId;
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            var belge = new EkstreBelgeEntity
            {
                Kaynak = "Kart",
                Banka = "Akbank",
                KartId = kart.Id,
                DosyaAdi = "ekstre.pdf",
                DosyaOzeti = Guid.NewGuid().ToString(),
                Yuklendi = f.Saat!.GetUtcNow().ToUnixTimeMilliseconds(),
                SatirlarJson = JsonSerializer.Serialize(new[] { new EkstreOkunanSatir(1, 1, "Kaynak 1", Today, "Market", 100m, "Cikis", "KartHarcama", "Hareket", "TRY", []) })
            };
            db.EkstreBelgeler.Add(belge);
            db.SaveChanges();
            belgeId = belge.Id;
        }
        var doc = (await c.GetFromJsonAsync<EkstreBelgeDto>($"/api/ekstre-aktar/{belgeId}", ct))!;
        var istek = new EkstreKaydetYaz(Guid.NewGuid(), doc.Surum, [new(1, Today, "Market", 100m, "KartHarcama", "Ozel", [new(1, 100m)])]);
        var onizleme = await Post<EkstreOnizlemeDto>(c, $"/api/ekstre-aktar/{doc.Id}/onizleme", istek);
        doc = await Post<EkstreBelgeDto>(c, $"/api/ekstre-aktar/{doc.Id}/kaydet", istek with { OnizlemeOzeti = onizleme.OnizlemeOzeti, TekrarOnay = true });
        const string ileti = "Bu karta PDF İçe Aktarma'dan ekstre belgesi ya da satırı bağlı; ekstre geçmişi korunduğundan kart silinemez. Yanlış satırları PDF İçe Aktarma bölümünden iptal edip kartı yeni kullanıma kapatın.";

        var (durum, govde) = await Sil(c, await Guncel(c, kart.Id));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal(ileti, Hata(govde));

        await Post<EkstreBelgeDto>(c, $"/api/ekstre-aktar/{doc.Id}/kayitlar/{Assert.Single(doc.Kayitlar).Id}/iptal", new EkstreIptalYaz(Guid.NewGuid(), "Yanlış kart"));
        (durum, govde) = await Sil(c, await Guncel(c, kart.Id));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal(ileti, Hata(govde));
        Assert.Contains(kart.Id, await KartKimlikleri(c));
    }

    /// <summary>Eski karttan geçen kart: takip başlangıcından önceki eski giderler ve eski kart ödemeleri kullanıcıca silinemez
    /// (geçmiş kasa etkisi); kart da silinmez.</summary>
    [Fact]
    public async Task Eski_karttan_gecen_kartin_eski_gideri_ya_da_eski_odemesi_silmeyi_engeller()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var giderli = EskiFinansTohumu.Kart(f, new KrediKartiYazDto("Eski giderli", Old.AddDays(4), Old.AddDays(14), 5_000m, 0m));
        EskiFinansTohumu.KartGideri(f, Old.AddDays(10), "Eski harcama", 100m, "MEZAT", giderli.Id);
        var gecen = await Post<KartTakipDto>(c, $"{Yol}/{giderli.Id}/gecis", new KartGecisYaz(Guid.NewGuid(), 0, Today, 100m, 100m, [new(1, 100m)], "Geçiş", true));
        var (durum, govde) = await Sil(c, gecen);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Bu kartın takip başlangıcından önceki eski giderleri var; geçmiş kasa etkisi korunduğundan kart silinemez. Kartı yeni kullanıma kapatın.", Hata(govde));

        var odemeli = EskiFinansTohumu.Kart(f, new KrediKartiYazDto("Eski ödemeli", Old.AddDays(4), Old.AddDays(14), 5_000m, 50m));
        EskiFinansTohumu.Kaydet(f, new KartOdemeEntity { KrediKartiId = odemeli.Id, Tarih = Old.AddDays(10), Tutar = 50m });
        gecen = await Post<KartTakipDto>(c, $"{Yol}/{odemeli.Id}/gecis", new KartGecisYaz(Guid.NewGuid(), 0, Today, 0m, 0m, [], "Geçiş", true));
        (durum, govde) = await Sil(c, gecen);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Bu kartın eski sürümden kalan ödeme kayıtları var; silinemez. Kartı yeni kullanıma kapatın.", Hata(govde));
        Assert.Equal(2, (await KartKimlikleri(c)).Count);
    }

    /// <summary>Eski kayıtsız geçişli kart: etkin eski borç devri "Devri düzelt" ile 0'a çekilince kart silinir.</summary>
    [Fact]
    public async Task Gecisli_kartin_eski_borc_devri_sifirlaninca_kart_silinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var eski = EskiFinansTohumu.Kart(f, new KrediKartiYazDto("Eski kart", Old.AddDays(4), Old.AddDays(14), 5_000m, 0m));
        var kart = await Post<KartTakipDto>(c, $"{Yol}/{eski.Id}/gecis", new KartGecisYaz(Guid.NewGuid(), 0, Today, 100m, 0m, [new(1, 100m)], "Geçiş", true));
        var (durum, govde) = await Sil(c, kart);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Kart silinemez; önce eski borç devrini Kartı düzenle bölümünden kalan borcu 0 yazarak düzeltin.", Hata(govde));

        var devir = Assert.Single(kart.Harcamalar);
        kart = await Post<KartTakipDto>(c, $"{Yol}/{kart.Id}/devir-duzelt", new KartDevirDuzeltYaz(Guid.NewGuid(), kart.Surum, devir.Id, 0m, 0m, [], "Devir yanlış"));
        (durum, govde) = await Sil(c, kart);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");
        KanallarAyni(once, await Panel(c));
    }

    [Fact]
    public async Task Takipte_olmayan_eski_kart_bu_uctan_silinmez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var eski = EskiFinansTohumu.Kart(f, new KrediKartiYazDto("Eski kart", Old.AddDays(4), Old.AddDays(14), 5_000m, 0m));
        var (durum, govde) = await Sil(c, eski.Id, new KartSilYaz(Guid.NewGuid(), 0, "Yanlış giriş"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Bu kart yeni takipte değil; eski kartlar bu ekrandan silinmez.", Hata(govde));
        Assert.Contains(eski.Id, await KartKimlikleri(c));
    }

    [Fact]
    public async Task Ayni_istek_tekrari_204_alir_farkli_icerikle_409_eski_surum_409_silinmis_404()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Kart(c);
        var (durum, govde) = await Sil(c, kart.Id, new KartSilYaz(Guid.NewGuid(), kart.Surum + 5, "Eski sürüm"));
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.Equal("Kayıt değişmiş. Yenileyip tekrar deneyin.", Hata(govde));

        var istek = new KartSilYaz(Guid.NewGuid(), kart.Surum, "Yanlış giriş");
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, kart.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.NoContent, (await Sil(c, kart.Id, istek)).Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Sil(c, kart.Id, istek with { Aciklama = "Başka" })).Durum);
        (durum, govde) = await Sil(c, kart.Id, new KartSilYaz(Guid.NewGuid(), kart.Surum, "Yine"));
        Assert.Equal(HttpStatusCode.NotFound, durum);
        Assert.Equal("Kart bulunamadı.", Hata(govde));
    }

    [Fact]
    public async Task Gerekcesiz_silme_400_kart_kalir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Kart(c);
        var (durum, govde) = await Sil(c, kart, "  ");
        Assert.Equal(HttpStatusCode.BadRequest, durum);
        Assert.Equal("Silme nedenini yazın.", Hata(govde));
        Assert.Equal([kart.Id], await KartKimlikleri(c));
    }

    /// <summary>Takip başlangıcı kapanmış aya düşen kart silinemez (ay kilidi); eski kartın eski uçtan silinmesi de kilitte reddedilmeye
    /// devam eder (kural daraltılmadı).</summary>
    [Fact]
    public async Task Kilitli_aya_dusen_kart_silinemez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Kart(c);
        var eski = EskiFinansTohumu.Kart(f, new KrediKartiYazDto("Eski kart", Old.AddDays(4), Old.AddDays(14), 5_000m, 0m));
        await AyiKapat(c, Old);
        var kasa = await Panel(c);

        var (durum, govde) = await Sil(c, kart);
        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.StartsWith($"{Month.AddDays(-1):yyyy-MM-dd} tarihine kadar dönem kilitli.", Hata(govde), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await c.DeleteAsync($"/api/kredikartlari/{eski.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(2, (await KartKimlikleri(c)).Count);
        KanallarAyni(kasa, await Panel(c));
    }

    /// <summary>Kilitli dönemden sonra başlayan kart, kilit sürerken silinir: iptal edilmiş iadenin hesap kaydı ve kilitli avansın
    /// dağıtım kaydı kartla birlikte kalkar. Bu kayıtlar tek başına kilitte silinemez (kural yalnız sahibiyle silinmeye açıldı).</summary>
    [Fact]
    public async Task Kilitten_sonra_baslayan_kartin_iade_ve_avans_kayitlari_kartla_birlikte_silinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var once = await Panel(c);
        var kart = await Odeme(c, await Kart(c, acilis: Old), 50m, Old.AddDays(9));
        await AyiKapat(c, Old);
        // Kilitli ağustos ödemesinin avansı bugünkü harcamaya ayrı dağıtım kaydıyla bağlanır (finance-8).
        kart = await Harcama(c, kart, 100m);
        var kaynak = kart.Harcamalar.Single();
        var avans = kart.Odemeler.Single(o => o.Tutar == 50m);
        var dagitim = Assert.Single(kart.Odemeler, o => o.AvansKaynakOdemeId == avans.Id);
        kart = await Harcama(c, kart, -30m, kaynak.Id);
        var iade = kart.Harcamalar.Single(h => h.Tutar < 0);
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            db.TakipIadeHesaplari.Remove(db.TakipIadeHesaplari.Single(x => x.HarcamaId == iade.Id));
            Assert.Throws<KilitliDonemException>(() => db.SaveChanges());
        }
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            db.TakipAvansTahsisleri.Remove(db.TakipAvansTahsisleri.Single(x => x.OdemeId == dagitim.Id));
            Assert.Throws<KilitliDonemException>(() => db.SaveChanges());
        }

        // Ağustos açılır (kilit temmuz sonunda kalır): ödeme, iade ve harcama iptal edilir, kart kilit sürerken silinir.
        Assert.Equal(Old.AddDays(-1), (await AyiKapat(c, Old, ac: true)).KilitliSonTarih);
        kart = await OdemeIptal(c, await Guncel(c, kart.Id), avans.Id);
        Assert.True(kart.Odemeler.Single(o => o.Id == dagitim.Id).Iptal);
        kart = await HarcamaIptal(c, kart, iade.Id);
        kart = await HarcamaIptal(c, kart, kaynak.Id);
        var (durum, govde) = await Sil(c, kart);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        KanallarAyni(once, await Panel(c));
        using var son = f.Services.CreateScope();
        var veri = son.ServiceProvider.GetRequiredService<KasaDbContext>();
        Assert.Empty(veri.TakipAvansTahsisleri);
        Assert.Empty(veri.TakipIadeHesaplari);
        Assert.Empty(veri.TakipKartOdemeler);
        Assert.Empty(veri.KrediKartlari);
    }

    /// <summary>Bildirimi gerçek üretici (BildirimServisi) yazar: Tur olay türüdür ("Kesim"), kart hedefte (/#cards/{id}) durur. Silme
    /// anında o kartın bildirimleri iptal olur (önceki günlerinki de: günlük yenileme yalnız bugünü uzlaştırır).</summary>
    [Fact]
    public async Task Kartin_uretilmis_bildirimleri_iptal_olur_baskasininki_kalir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Kart(c, "Silinecek", kesimGunu: Today.Day);
        var kalan = await Kart(c, "Kalan", kesimGunu: Today.Day);
        using (var kapsam = f.Services.CreateScope())
            await ActivatorUtilities.CreateInstance<BildirimServisi>(kapsam.ServiceProvider, NullLogger<BildirimServisi>.Instance).Yenile(ct);
        List<BildirimEntity> Aktif()
        {
            using var kapsam = f.Services.CreateScope();
            return [.. kapsam.ServiceProvider.GetRequiredService<KasaDbContext>().Set<BildirimEntity>().Where(b => !b.Iptal)];
        }
        var silinecek = Assert.Single(Aktif(), b => b.Hedef == $"/#cards/{kart.Id}");
        Assert.Equal(TakipOlayTurleri.Kesim, silinecek.Tur);
        Assert.Single(Aktif(), b => b.Hedef == $"/#cards/{kalan.Id}");

        var (durum, govde) = await Sil(c, await Guncel(c, kart.Id));
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        Assert.DoesNotContain(Aktif(), b => b.Hedef == $"/#cards/{kart.Id}");
        Assert.Single(Aktif(), b => b.Hedef == $"/#cards/{kalan.Id}");
    }

    [Fact]
    public async Task Izleyici_karti_silemez()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kart = await Kart(c);
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-kart-sifresi" }, ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-kart-sifresi" }, ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Sil(izleyici, kart)).Durum);
        Assert.Equal([kart.Id], await KartKimlikleri(c));
    }

    [Fact]
    public async Task Silinmis_kartin_eski_istegi_tekrar_gelince_409_alir()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = Fabrika();
        using var c = await Editor(f);
        var acilis = new KartTakipYaz(Guid.NewGuid(), 0, "Yanlış kart", 10_000m, 5, 15, Month.AddMonths(-2), 0m, []);
        var kart = await Post<KartTakipDto>(c, Yol, acilis);
        var harcamaIstegi = new KartHarcamaYaz(Guid.NewGuid(), kart.Surum, Today, "Malzeme", 100m, 1, null, [new(1, 100m)]);
        kart = await Post<KartTakipDto>(c, $"{Yol}/{kart.Id}/harcamalar", harcamaIstegi);
        kart = await HarcamaIptal(c, kart, Assert.Single(kart.Harcamalar).Id);
        var (durum, govde) = await Sil(c, kart);
        Assert.True(durum == HttpStatusCode.NoContent, $"{durum}: {govde}");

        using var acilisTekrari = await c.PostAsJsonAsync(Yol, acilis, ct);
        var acilisGovdesi = await acilisTekrari.Content.ReadAsStringAsync(ct);
        Assert.True(acilisTekrari.StatusCode == HttpStatusCode.Conflict, $"{acilisTekrari.StatusCode}: {acilisGovdesi}");
        Assert.Equal("Bu kayıt silinmiş.", Hata(acilisGovdesi));

        using var harcamaTekrari = await c.PostAsJsonAsync($"{Yol}/{kart.Id}/harcamalar", harcamaIstegi, ct);
        var harcamaGovdesi = await harcamaTekrari.Content.ReadAsStringAsync(ct);
        Assert.True(harcamaTekrari.StatusCode == HttpStatusCode.Conflict, $"{harcamaTekrari.StatusCode}: {harcamaGovdesi}");
        Assert.Equal("Bu kayıt silinmiş.", Hata(harcamaGovdesi));
    }
}
