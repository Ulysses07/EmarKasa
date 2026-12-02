using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kasa.Api.Tests;

/// <summary>Aylık gider türü dağılımı ve POS komisyonu oranı (docs/specs/2026-12-02-gider-turleri.md "API": "Aylık tür dağılımı",
/// "Brüt kart satışı"; "Bankanın satır kalıpları"). Satırlar spec'teki kalıplarla, uydurma üye işyeri numarası ve tutarla kurulur.
/// Testlerin "bugün"ü 25 Eylül 2026'dır; Eylül açık aydır.</summary>
public class GiderTuruRaporTests
{
    private static DateOnly Bugun => KasaWebFactory.VarsayilanBugun;
    private static DateOnly Eylul(int gun) => new(2026, 9, gun);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Uydurma üye işyeri numaraları: Web web POS, Magaza mağaza (fiziki) POS, Vpos yalnız "VPOS" yazan web üye işyeri.
    private const string Web = "700100200";
    private const string Magaza = "700100300";
    private const string Vpos = "700100400";
    private static string Kart(string isyeri, string metin) => $"Kart İşlemleri - İşyeri:{isyeri} (Satış) {metin}";
    private static readonly string WebBrut = Kart(Web, "N019 Yurt İçi Kredi Kartı WebPOS İşlemi");
    private static readonly string WebBankaKarti = Kart(Web, "O130 QNB Banka Kartı İşlemi");
    private static readonly string WebPesin = Kart(Web, "N019 Yurt İçi Kredi Kartı WebPOS Üye İşyeri Ücreti - Peşin");
    private static readonly string WebBankaKartiBsmv = Kart(Web, "O130 QNB Banka Kartı İşlemi BSMV");
    private static readonly string MagazaBrut = Kart(Magaza, "O033 QNB Kredi Kartı İşlemi");
    private static readonly string MagazaTaksitliBrut = Kart(Magaza, "E005 Enpara K. K. POS Tek Tak. Satış Taksitli İşlem");
    private static readonly string MagazaPesin = Kart(Magaza, "O033 QNB Kredi Kartı Üye İşyeri Ücreti - Peşin");
    private static readonly string MagazaBsmv = Kart(Magaza, "O033 QNB Kredi Kartı İşlemi BSMV");
    private const string EftUcreti = "Transfer İşlemleri - 5566 EFT Ücreti";
    private const string KartOdemesi = "Kart İşlemleri - Cep Şube 1234 nolu kart ödemesi";

    /// <summary>Banka belgesinin bir hareketi: tutar işaretli (giriş +, çıkış −), bakiye kaynak satırında yazılı.</summary>
    private sealed record Hareket(DateOnly Tarih, string Aciklama, decimal Tutar, decimal Bakiye);

    private static async Task<HttpClient> Editor(KasaWebFactory f)
    {
        var c = await f.EditorClientAsync();
        (await c.PutAsJsonAsync("/api/ayarlar", new { takipBaslangic = new DateOnly(Bugun.Year, 1, 1), kasaAcilisDevri = 1000m }, Ct)).EnsureSuccessStatusCode();
        return c;
    }

    /// <summary>Okunmuş banka belgesi (PDF okuyucusunun sakladığı biçimde): kaynak satır tarih, açıklama, tutar ve bakiyeyi taşır.</summary>
    private static async Task<EkstreBelgeDto> Belge(KasaWebFactory f, HttpClient c, params Hareket[] hareketler)
    {
        var satirlar = hareketler.Select((h, i) => new EkstreOkunanSatir(i + 1, 1,
            string.Create(CultureInfo.InvariantCulture, $"{h.Tarih:dd.MM.yyyy} {h.Aciklama} {h.Tutar:0.00} {h.Bakiye:0.00}"), h.Tarih, h.Aciklama,
            Math.Abs(h.Tutar), h.Tutar > 0 ? "Giris" : "Cikis", h.Tutar > 0 ? EkstreIslemTurleri.Gelir : EkstreIslemTurleri.Gider, "Hareket", "TRY", [])).ToArray();
        int id;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KasaDbContext>();
            var d = new EkstreBelgeEntity
            {
                Kaynak = EkstreKaynaklari.Banka,
                Banka = "Akbank",
                HesapAdi = "İş hesabı",
                DosyaAdi = "hareketler.pdf",
                DosyaOzeti = Guid.NewGuid().ToString(),
                Yuklendi = f.Saat!.GetUtcNow().ToUnixTimeMilliseconds(),
                SatirlarJson = JsonSerializer.Serialize(satirlar),
                UyarilarJson = "[]"
            };
            db.EkstreBelgeler.Add(d);
            db.SaveChanges();
            id = d.Id;
        }
        return (await c.GetFromJsonAsync<EkstreBelgeDto>($"/api/ekstre-aktar/{id}", Ct))!;
    }

    /// <summary>Excel banka dışa aktarımını yükler (gerçek Excel okuyucusu): tarih, açıklama, işaretli tutar ve bakiye sütunları.</summary>
    private static Task<EkstreBelgeDto> ExcelBelge(HttpClient c, params Hareket[] hareketler) =>
        ExcelYukle(c, [["Tarih", "Açıklama", "Tutar (TL)", "Bakiye"], .. hareketler.Select(h => new object?[] { h.Tarih, h.Aciklama, h.Tutar, h.Bakiye })]);

    /// <summary>Bakiye sütunu olmayan Excel banka dışa aktarımı (hareketin bakiyesi yazılmaz).</summary>
    private static Task<EkstreBelgeDto> BakiyesizExcelBelge(HttpClient c, params Hareket[] hareketler) =>
        ExcelYukle(c, [["Tarih", "Açıklama", "Tutar (TL)"], .. hareketler.Select(h => new object?[] { h.Tarih, h.Aciklama, h.Tutar })]);

    private static async Task<EkstreBelgeDto> ExcelYukle(HttpClient c, object?[][] satirlar)
    {
        var dosya = TestExcel.Xlsx(("Hareketler", satirlar));
        using var form = new MultipartFormDataContent
        { { new StringContent("Banka"), "kaynak" }, { new StringContent("Akbank"), "banka" }, { new StringContent("İş hesabı"), "hesapAdi" }, { new ByteArrayContent(dosya), "dosya", "hareketler.xlsx" } };
        var r = await c.PostAsync("/api/ekstre-aktar/yukle", form, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<EkstreBelgeDto>(Ct))!;
    }

    /// <summary>Belgenin satırını gider olarak kaydeder (önizleme + kaydet).</summary>
    private static async Task<EkstreBelgeDto> Gider(HttpClient c, EkstreBelgeDto d, string? giderTuru, string dagilim, params int[] nolar)
    {
        var satirlar = nolar.Select(no =>
        {
            var s = d.Satirlar.Single(s => s.No == no);
            return new EkstreSatirYaz(no, s.Tarih!.Value, s.Aciklama, s.Tutar!.Value, EkstreIslemTurleri.Gider, dagilim, [], GiderTuru: giderTuru);
        }).ToList();
        var istek = new EkstreKaydetYaz(Guid.NewGuid(), d.Surum, satirlar);
        var r = await c.PostAsJsonAsync($"/api/ekstre-aktar/{d.Id}/onizleme", istek, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        var onizleme = (await r.Content.ReadFromJsonAsync<EkstreOnizlemeDto>(Ct))!;
        r = await c.PostAsJsonAsync($"/api/ekstre-aktar/{d.Id}/kaydet", istek with { OnizlemeOzeti = onizleme.OnizlemeOzeti, TekrarOnay = true }, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<EkstreBelgeDto>(Ct))!;
    }

    private static async Task<JsonElement> Islem(HttpClient c, DateOnly tarih, string cari, decimal tutar, string kanal, string tip, string? giderTuru = null)
    {
        var r = await c.PostAsJsonAsync("/api/islemler", new { tarih, cari, tutarTl = tutar, kanal, tip, giderTuru }, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).Clone();
    }

    private static async Task TurDegistir(HttpClient c, int islemId, string giderTuru)
    {
        var surum = (await c.GetFromJsonAsync<JsonElement>($"/api/islemler/{islemId}", Ct)).GetProperty("surum").GetInt32();
        var r = await c.PutAsJsonAsync($"/api/islemler/{islemId}/gider-turu", new { giderTuru, surum }, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
    }

    private static string Yol(int yil, int ay) => $"/api/rapor/gider-turleri?yil={yil}&ay={ay}";

    private static async Task<GiderTuruRaporuDto> Rapor(HttpClient c, int yil = 2026, int ay = 9)
    {
        var r = await c.GetAsync(Yol(yil, ay), Ct);
        Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode}: {await r.Content.ReadAsStringAsync(Ct)}");
        return (await r.Content.ReadFromJsonAsync<GiderTuruRaporuDto>(Ct))!;
    }

    private static GiderTuruSatiri Satir(GiderTuruRaporuDto rapor, string? tur) => rapor.Satirlar.Single(s => s.Tur == tur);

    private static GiderTuruKanalTutari K(string kanal, decimal tutar) => new(kanal, tutar);

    /// <summary>Tür dağılımının her kanal toplamı aylık raporun o kanalın gider toplamına (cari + sabit + kart) eşittir; Genel ve dağılım
    /// bekleyen de aylık raporla aynıdır.</summary>
    private static async Task AylikRaporlaAyni(HttpClient c, GiderTuruRaporuDto rapor)
    {
        var aylik = await c.GetFromJsonAsync<AylikRapor>($"/api/rapor/aylik?yil={rapor.Yil}&ay={rapor.Ay}", Ct);
        Assert.NotNull(aylik);
        foreach (var kanal in aylik.Kanallar)
            Assert.Equal(kanal.CariGiden + kanal.SabitGider + kanal.KrediKarti, rapor.Satirlar.Sum(s => s.Kanallar.Single(k => k.Kanal == kanal.Kanal).Tutar));
        Assert.All(rapor.Satirlar, s => Assert.Equal(aylik.Kanallar.Select(k => k.Kanal), s.Kanallar.Select(k => k.Kanal)));
        Assert.Equal(aylik.Kanallar.Sum(k => k.OrtakPay), rapor.Satirlar.Sum(s => s.Ortak));
        Assert.Equal(aylik.GenelGider, rapor.Satirlar.Sum(s => s.Genel));
        Assert.Equal(aylik.DagilimBekleyenTutar, rapor.Satirlar.Sum(s => s.DagilimBekleyen));
    }

    [Fact]
    public async Task Pos_komisyonu_ve_orani_web_ve_magaza_ayri()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Belge(f, c,
            new(Eylul(8), WebBrut, 10_000m, 110_000m),
            // Web üye işyerinin "WebPOS" yazmayan satırı da web sayılır (numara kuralı).
            new(Eylul(8), WebBankaKarti, 2_000m, 112_000m),
            new(Eylul(9), MagazaBrut, 5_000m, 117_000m),
            new(Eylul(8), WebPesin, -300m, 116_700m),
            new(Eylul(8), WebBankaKartiBsmv, -18m, 116_682m),
            new(Eylul(9), MagazaPesin, -150m, 116_532m),
            new(Eylul(9), MagazaBsmv, -7.50m, 116_524.50m),
            new(Eylul(10), EftUcreti, -8m, 116_516.50m),
            // Brüt satış sayılmayanlar: kart ödemesi (çıkış) ve geri gelen üye işyeri ücreti (giriş ama ücret).
            new(Eylul(11), KartOdemesi, -5_000m, 111_516.50m),
            new(Eylul(12), WebPesin, 20m, 111_536.50m));
        d = await Gider(c, d, GiderTurleri.PosKomisyonu, DagilimBicimleri.Genel, 4, 5, 6, 7);
        await Gider(c, d, GiderTurleri.BankaMasrafi, DagilimBicimleri.Genel, 8);

        var rapor = await Rapor(c);

        Assert.Equal((2026, 9), (rapor.Yil, rapor.Ay));
        Assert.Null(rapor.Uyari);
        Assert.Equal(new PosKalemiDto(17_000m, 475.50m, 0.0280m), rapor.Pos.Toplam);
        Assert.Equal(new PosKalemiDto(12_000m, 318m, 0.0265m), rapor.Pos.Web);
        Assert.Equal(new PosKalemiDto(5_000m, 157.50m, 0.0315m), rapor.Pos.Magaza);
        var pos = Satir(rapor, GiderTurleri.PosKomisyonu);
        Assert.Equal("POS komisyonu (BSMV dahil)", pos.Ad);
        Assert.Equal((475.50m, 475.50m), (pos.Genel, pos.Toplam));
        Assert.Equal((8m, 8m), (Satir(rapor, GiderTurleri.BankaMasrafi).Genel, Satir(rapor, GiderTurleri.BankaMasrafi).Toplam));
        Assert.Equal(new string?[] { GiderTurleri.PosKomisyonu, GiderTurleri.BankaMasrafi }, rapor.Satirlar.Select(s => s.Tur));
        await AylikRaporlaAyni(c, rapor);
    }

    [Fact]
    public async Task Vpos_yazan_web_uye_isyeri_satiri_web_sayilir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var vposBrut = Kart(Vpos, "E008 Enpara K. K. VPOS Tek Tak. Satış Taksitli İşlem");
        var vposBankaKarti = Kart(Vpos, "O130 QNB Banka Kartı İşlemi");
        var vposBsmv = Kart(Vpos, "O130 QNB Banka Kartı İşlemi BSMV");
        var d = await Belge(f, c,
            new(Eylul(14), vposBrut, 4_000m, 104_000m),
            new(Eylul(14), vposBankaKarti, 1_000m, 105_000m),
            new(Eylul(14), vposBsmv, -20m, 104_980m),
            // "POS" tek başına web değildir.
            new(Eylul(15), MagazaTaksitliBrut, 3_000m, 107_980m));
        await Gider(c, d, GiderTurleri.PosKomisyonu, DagilimBicimleri.Genel, 3);

        var rapor = await Rapor(c);

        Assert.Equal(new PosKalemiDto(5_000m, 20m, 0.0040m), rapor.Pos.Web);
        Assert.Equal(new PosKalemiDto(3_000m, 0m, 0m), rapor.Pos.Magaza);
        Assert.Equal(new PosKalemiDto(8_000m, 20m, 0.0025m), rapor.Pos.Toplam);
        Assert.Equal(Vpos, PosOzeti.UyeIsyeriNumarasi(vposBsmv));
        Assert.Null(PosOzeti.UyeIsyeriNumarasi(KartOdemesi));
        Assert.Equal([Vpos], PosOzeti.WebNumaralari([vposBankaKarti, vposBsmv, vposBrut, MagazaTaksitliBrut, MagazaBsmv, EftUcreti]));
        Assert.Empty(PosOzeti.WebNumaralari([vposBankaKarti, vposBsmv, MagazaTaksitliBrut]));
    }

    [Fact]
    public async Task Ayni_donemi_kapsayan_iki_belge_brutu_iki_kez_saymaz()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var ilk = await Belge(f, c,
            new(Eylul(5), WebBrut, 6_000m, 106_000m),
            new(Eylul(6), MagazaBrut, 2_500m, 108_500m),
            new(Eylul(6), WebPesin, -150m, 108_350m));
        await Gider(c, ilk, GiderTurleri.PosKomisyonu, DagilimBicimleri.Genel, 3);
        // İkinci belge Ağustos sonundan Eylül'ün ortasına: ilk belgenin satırları aynen (aynı kaynak satır) yeniden gelir.
        await Belge(f, c,
            new(new DateOnly(2026, 8, 31), MagazaBrut, 7_000m, 100_000m),
            new(Eylul(5), WebBrut, 6_000m, 106_000m),
            new(Eylul(6), MagazaBrut, 2_500m, 108_500m),
            new(Eylul(6), WebPesin, -150m, 108_350m),
            // Aynı gün aynı tutarlı ama ayrı satış (bakiyesi farklı) ayrıca sayılır.
            new(Eylul(16), WebBrut, 6_000m, 114_350m),
            new(Eylul(18), WebBrut, 1_500m, 115_850m));

        var rapor = await Rapor(c);

        Assert.Equal(new PosKalemiDto(13_500m, 150m, 0.0111m), rapor.Pos.Web);
        Assert.Equal(new PosKalemiDto(2_500m, 0m, 0m), rapor.Pos.Magaza);
        Assert.Equal(new PosKalemiDto(16_000m, 150m, 0.0094m), rapor.Pos.Toplam);
        // Ağustos'un satırı yalnız Ağustos'ta.
        var agustos = await Rapor(c, 2026, 8);
        Assert.Equal(new PosKalemiDto(7_000m, 0m, 0m), agustos.Pos.Magaza);
        Assert.Equal(new PosKalemiDto(0m, 0m, null), agustos.Pos.Web);
    }

    [Fact]
    public async Task Ayni_donemi_kapsayan_iki_excel_belgesi_brutu_iki_kez_saymaz()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // Bakiye sütunlu Excel'de ilk satırın yönü bakiyeden doğrulanamaz (Belirsiz): iki dosya da satış olmayan bir satırla başlar.
        var ilk = await ExcelBelge(c,
            new(Eylul(1), EftUcreti, -8m, 100_000m),
            new(Eylul(5), WebBrut, 6_000m, 106_000m),
            new(Eylul(6), MagazaBrut, 2_500m, 108_500m));
        // İkinci dışa aktarım Ağustos sonundan başlar: ilk belgenin hareketleri başka Excel satırlarında yeniden gelir.
        var ikinci = await ExcelBelge(c,
            new(new DateOnly(2026, 8, 28), EftUcreti, -8m, 93_008m),
            new(new DateOnly(2026, 8, 31), MagazaBrut, 7_000m, 100_008m),
            new(Eylul(1), EftUcreti, -8m, 100_000m),
            new(Eylul(5), WebBrut, 6_000m, 106_000m),
            new(Eylul(6), MagazaBrut, 2_500m, 108_500m),
            new(Eylul(16), WebBrut, 6_000m, 114_500m),
            new(Eylul(18), WebBrut, 1_500m, 116_000m));
        // Senaryonun dayanağı: yinelenen hareketler iki belgede de giriş, kaynak satırları Excel satır numarasıyla başlar ve farklıdır.
        foreach (var gun in new[] { Eylul(5), Eylul(6) })
        {
            var (a, b) = (ilk.Satirlar.Single(s => s.Tarih == gun), ikinci.Satirlar.Single(s => s.Tarih == gun));
            Assert.Equal(("Giris", "Giris"), (a.Yon, b.Yon));
            Assert.StartsWith("Excel satır ", a.KaynakSatir);
            Assert.NotEqual(a.KaynakSatir, b.KaynakSatir);
        }

        var rapor = await Rapor(c);

        Assert.Equal(new PosKalemiDto(13_500m, 0m, 0m), rapor.Pos.Web);
        Assert.Equal(new PosKalemiDto(2_500m, 0m, 0m), rapor.Pos.Magaza);
        Assert.Equal(new PosKalemiDto(16_000m, 0m, 0m), rapor.Pos.Toplam);
        Assert.Equal(new PosKalemiDto(7_000m, 0m, 0m), (await Rapor(c, 2026, 8)).Pos.Toplam);
    }

    [Fact]
    public async Task Ayni_belgedeki_ayni_gun_ayni_tutarli_iki_satis_ikisi_de_sayilir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // Bakiye sütunu olmayan Excel: aynı gün, aynı açıklama ve tutarlı iki ayrı satış yalnız Excel satır numarasında ayrışır. (Okuyucu
        // işaretin anlamını belgede çıkış da varsa çözer; her iki dosyada da bir EFT ücreti var.)
        var ilk = await BakiyesizExcelBelge(c,
            new(Eylul(9), EftUcreti, -8m, 0m),
            new(Eylul(10), WebBrut, 4_000m, 0m),
            new(Eylul(10), WebBrut, 4_000m, 0m),
            new(Eylul(11), MagazaBrut, 1_000m, 0m));
        // Aynı dönemi kapsayan ikinci dışa aktarım: aynı iki satış başka satırlarda yeniden gelir, bir satış daha eklenir.
        var ikinci = await BakiyesizExcelBelge(c,
            new(Eylul(9), EftUcreti, -8m, 0m),
            new(Eylul(10), WebBrut, 4_000m, 0m),
            new(Eylul(10), WebBrut, 4_000m, 0m),
            new(Eylul(11), MagazaBrut, 1_000m, 0m),
            new(Eylul(12), WebBrut, 4_000m, 0m));
        // Senaryonun dayanağı: satışlar giriş; iki satışın kaynak satırları satır numarası dışında aynı.
        Assert.All(ilk.Satirlar.Concat(ikinci.Satirlar).Where(s => s.Aciklama != EftUcreti), s => Assert.Equal("Giris", s.Yon));
        foreach (var d in new[] { ilk, ikinci })
        {
            var kaynaklar = d.Satirlar.Where(s => s.Tarih == Eylul(10)).Select(s => s.KaynakSatir).ToList();
            Assert.Equal(2, kaynaklar.Distinct().Count());
            Assert.Single(kaynaklar.Select(k => k[(k.IndexOf(": ", StringComparison.Ordinal) + 2)..]).Distinct());
        }

        var rapor = await Rapor(c);

        Assert.Equal(new PosKalemiDto(12_000m, 0m, 0m), rapor.Pos.Web);
        Assert.Equal(new PosKalemiDto(1_000m, 0m, 0m), rapor.Pos.Magaza);
        Assert.Equal(new PosKalemiDto(13_000m, 0m, 0m), rapor.Pos.Toplam);
    }

    [Fact]
    public async Task Elle_girilen_pos_komisyonu_yalniz_toplamda()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Belge(f, c,
            new(Eylul(10), WebBrut, 10_000m, 110_000m),
            new(Eylul(10), WebPesin, -250m, 109_750m));
        await Gider(c, d, GiderTurleri.PosKomisyonu, DagilimBicimleri.Genel, 2);
        await Islem(c, Eylul(12), "POS komisyon farkı", 50m, "MEZAT", "Cari", GiderTurleri.PosKomisyonu);

        var rapor = await Rapor(c);

        Assert.Equal(new PosKalemiDto(10_000m, 300m, 0.0300m), rapor.Pos.Toplam);
        Assert.Equal(new PosKalemiDto(10_000m, 250m, 0.0250m), rapor.Pos.Web);
        Assert.Equal(new PosKalemiDto(0m, 0m, null), rapor.Pos.Magaza);
        var pos = Satir(rapor, GiderTurleri.PosKomisyonu);
        Assert.Equal([K("MEZAT", 50m), K("PERAKENDE", 0m), K("TOPTAN", 0m)], pos.Kanallar);
        Assert.Equal((250m, 300m), (pos.Genel, pos.Toplam));
        await AylikRaporlaAyni(c, rapor);
    }

    [Fact]
    public async Task Web_pos_oraniyla_bolunen_komisyon_toptan_ve_mezata_ayni_oranla_gelir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        foreach (var (kanal, webPos) in new[] { ("TOPTAN", 300_000m), ("MEZAT", 100_000m) })
        {
            var r = await c.PutAsJsonAsync("/api/gelenler", new { donemStart = Eylul(1), kanal, tutarTl = webPos, webPosTutarTl = webPos }, Ct);
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        }
        var d = await Belge(f, c,
            new(Eylul(10), WebBrut, 20_000m, 120_000m),
            new(Eylul(10), WebPesin, -400m, 119_600m));
        await Gider(c, d, GiderTurleri.PosKomisyonu, DagilimBicimleri.WebPosOrani, 2);

        var rapor = await Rapor(c);

        var pos = Satir(rapor, GiderTurleri.PosKomisyonu);
        Assert.Equal([K("MEZAT", 100m), K("PERAKENDE", 0m), K("TOPTAN", 300m)], pos.Kanallar);
        Assert.Equal((0m, 0m, 400m), (pos.Genel, pos.Ortak, pos.Toplam));
        Assert.Equal(new PosKalemiDto(20_000m, 400m, 0.0200m), rapor.Pos.Web);
        await AylikRaporlaAyni(c, rapor);
    }

    [Fact]
    public async Task Tur_eklemek_hicbir_kanal_bakiyesini_ve_ay_sonucunu_degistirmez()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var tedarik = (await Islem(c, Eylul(3), "Deneme Tedarik", 120m, "MEZAT", "Cari")).GetProperty("id").GetInt32();
        var kira = (await Islem(c, Eylul(4), "Deneme Kira", 90m, KanalEtiketleri.Ortak, "SabitGider")).GetProperty("id").GetInt32();
        var kargo = (await Islem(c, new DateOnly(2026, 8, 20), "Deneme Kargo", 45m, "TOPTAN", "Cari")).GetProperty("id").GetInt32();
        var d = await Belge(f, c, new Hareket(Eylul(10), WebPesin, -60m, 99_940m));
        var ekstreIslemi = (await Gider(c, d, "", DagilimBicimleri.Genel, 1)).Kayitlar.Single().IslemId!.Value;
        string[] yollar = ["/api/rapor/panel", "/api/rapor/haftalik", "/api/rapor/aylik?yil=2026&ay=9", "/api/rapor/aylik?yil=2026&ay=8"];
        var once = new List<string>();
        foreach (var yol in yollar)
            once.Add(await c.GetStringAsync(yol, Ct));
        var turOnce = await Rapor(c);
        Assert.Equal(new string?[] { null }, turOnce.Satirlar.Select(s => s.Tur));

        await TurDegistir(c, tedarik, GiderTurleri.Tedarikci);
        await TurDegistir(c, kira, GiderTurleri.KiraAidat);
        await TurDegistir(c, kargo, GiderTurleri.KargoNakliye);
        await TurDegistir(c, ekstreIslemi, GiderTurleri.PosKomisyonu);

        for (var i = 0; i < yollar.Length; i++)
            Assert.Equal(once[i], await c.GetStringAsync(yollar[i], Ct));
        var turSonra = await Rapor(c);
        Assert.Equal(new string?[] { GiderTurleri.Tedarikci, GiderTurleri.PosKomisyonu, GiderTurleri.KiraAidat }, turSonra.Satirlar.Select(s => s.Tur));
        var kanallar = turOnce.Satirlar[0].Kanallar.Select(k => k.Kanal).ToList();
        foreach (var kanal in kanallar)
            Assert.Equal(turOnce.Satirlar.Sum(s => s.Kanallar.Single(k => k.Kanal == kanal).Tutar), turSonra.Satirlar.Sum(s => s.Kanallar.Single(k => k.Kanal == kanal).Tutar));
        Assert.Equal((90m, 60m), (turSonra.Satirlar.Sum(s => s.Ortak), turSonra.Satirlar.Sum(s => s.Genel)));
        Assert.Equal(GiderTurleri.KargoNakliye, Assert.Single((await Rapor(c, 2026, 8)).Satirlar).Tur);
        await AylikRaporlaAyni(c, turSonra);
    }

    [Fact]
    public async Task Izleyici_tur_dagilimini_okur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Islem(c, Eylul(3), "Deneme Tedarik", 120m, "MEZAT", "Cari", GiderTurleri.Tedarikci);
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleme-sifre" }, Ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { sifre = "izleme-sifre" }, Ct)).EnsureSuccessStatusCode();

        var rapor = await Rapor(izleyici);

        Assert.Equal([K("MEZAT", 120m), K("PERAKENDE", 0m), K("TOPTAN", 0m)], Satir(rapor, GiderTurleri.Tedarikci).Kanallar);
        // Yetki ve yıl/ay doğrulaması aylık raporla aynı.
        using var anonim = f.CreateClient();
        Assert.Equal((await anonim.GetAsync("/api/rapor/aylik?yil=2026&ay=9", Ct)).StatusCode, (await anonim.GetAsync(Yol(2026, 9), Ct)).StatusCode);
        foreach (var (yil, ay) in new[] { (2026, 13), (2026, 0), (1999, 5) })
        {
            var aylik = await izleyici.GetAsync($"/api/rapor/aylik?yil={yil}&ay={ay}", Ct);
            var tur = await izleyici.GetAsync(Yol(yil, ay), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, tur.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, aylik.StatusCode);
            Assert.Equal((await aylik.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").GetRawText(),
                (await tur.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").GetRawText());
        }
    }

    [Fact]
    public async Task Kilitli_ayda_dagilim_gorunur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var agustos = new DateOnly(2026, 8, 1);
        await Islem(c, agustos.AddDays(4), "Deneme Tedarik", 120m, "MEZAT", "Cari", GiderTurleri.Tedarikci);
        await Islem(c, agustos.AddDays(5), "Deneme Kira", 90m, KanalEtiketleri.Ortak, "SabitGider", GiderTurleri.KiraAidat);
        await Islem(c, agustos.AddDays(6), "Deneme Gider", 30m, "TOPTAN", "Cari");
        var durum = await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", Ct);
        (await c.PostAsJsonAsync("/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), durum!.Surum, 2026, 8, "Ay tamamlandı"), Ct)).EnsureSuccessStatusCode();
        var donmus = await c.GetStringAsync("/api/rapor/aylik?yil=2026&ay=8", Ct);
        Assert.Contains("\"dondurulmus\":true", donmus);

        var rapor = await Rapor(c, 2026, 8);

        Assert.Null(rapor.Uyari);
        Assert.Equal(new string?[] { GiderTurleri.Tedarikci, GiderTurleri.KiraAidat, null }, rapor.Satirlar.Select(s => s.Tur));
        Assert.Equal([K("MEZAT", 120m), K("PERAKENDE", 0m), K("TOPTAN", 0m)], Satir(rapor, GiderTurleri.Tedarikci).Kanallar);
        Assert.Equal(90m, Satir(rapor, GiderTurleri.KiraAidat).Ortak);
        await AylikRaporlaAyni(c, rapor);

        // Kapatılmış ayın kaydı sonradan (kilit kurallarını aşan bir yoldan: doğrudan SQL) değişirse dağılım kayıtları olduğu gibi
        // gösterir ve uyarır; dondurulmuş rapor değişmez.
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KasaDbContext>();
            var mezat = db.Kanallar.Single(k => k.Ad == "MEZAT").Id;
            db.Database.ExecuteSql($"""INSERT INTO Islemler (Tarih, Cari, TutarTl, Kanal, KanalId, Tip, GiderTuru) VALUES ('2026-08-10', 'Sonradan', '40', 'MEZAT', {mezat}, 0, {GiderTurleri.Diger})""");
        }
        var sonra = await Rapor(c, 2026, 8);
        Assert.Equal("Bu ay kapatıldıktan sonra kayıtları değişti; tür dağılımı kapatılmış rapordan farklı.", sonra.Uyari);
        Assert.Equal([K("MEZAT", 40m), K("PERAKENDE", 0m), K("TOPTAN", 0m)], Satir(sonra, GiderTurleri.Diger).Kanallar);
        Assert.Equal(donmus, await c.GetStringAsync("/api/rapor/aylik?yil=2026&ay=8", Ct));
    }
}
