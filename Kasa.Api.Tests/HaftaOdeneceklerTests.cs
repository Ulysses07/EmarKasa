using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.HaftaAyrintisiTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Haftanın ödenecekleri, gecikmişler ve tahmini hafta sonu (docs/specs/2026-12-03-haftanin-ayrintisi.md "Ödenecekler", "Gecikmiş",
/// "Tahmini hafta sonu"): dönemin vadesi içindeki ödenmemiş verilen çek ve senet, takipli kart ekstresi, bekleyen takipli kredi taksidi,
/// planlanmış aylık gider ve bugünden sonraya tarihli kayıtlı gider; bu haftada vadesi geçmişler de "gecikmiş". Bir kalem hem ödenen hem
/// ödenecek değildir; kanal payı bilinmeyen tutar kanal dışıdır. Tutarlar, adlar ve kişiler uydurmadır. "Bugün" 18 Kasım 2026 çarşamba
/// (bu hafta 16–22 Kasım); takip başlangıcı 7 Ekim 2026.
/// </summary>
public class HaftaOdeneceklerTests
{
    private const string KesilmemisNotu = "Ekstre henüz kesilmedi, tutar artabilir.";
    private static DateOnly Aralik(int gun) => new(2026, 12, gun);
    private static DateOnly Ekim(int gun) => new(2026, 10, gun);

    private static Task<CekDto> Cek(HttpClient c, string no, string kisi, decimal tutar, DateOnly vade, string kanal, bool teminat = false, string tur = CekTurleri.Cek,
        string yon = CekYonleri.Verilen) =>
        AltinTohum.Post<CekDto>(c, "/api/takip/cekler", new CekYaz(Guid.NewGuid(), 0, tur, yon, no, tur == CekTurleri.Cek ? "Deneme Bankası" : null, kisi, tutar, vade,
            yon == CekYonleri.Verilen ? kanal : null, teminat, null, null));

    private static Task<CekDto> CekHareketi(HttpClient c, CekDto cek, string tur, DateOnly tarih, decimal tutar = 0m) =>
        AltinTohum.Post<CekDto>(c, $"/api/takip/cekler/{cek.Id}/hareketler", new CekHareketYaz(Guid.NewGuid(), cek.Surum, tur, tarih, tutar, null, null, null));

    private static Task<KartTakipDto> Kart(HttpClient c, string ad, int kesim, int sonOdeme) =>
        AltinTohum.Post<KartTakipDto>(c, "/api/takip/kartlar", new KartTakipYaz(Guid.NewGuid(), 0, ad, 50_000m, kesim, sonOdeme, Baslangic, 0m, []));

    private static Task<KartTakipDto> Harcama(HttpClient c, KartTakipDto kart, DateOnly tarih, string aciklama, decimal tutar, IReadOnlyList<KanalPayYaz> paylar, int taksit = 1) =>
        AltinTohum.Post<KartTakipDto>(c, $"/api/takip/kartlar/{kart.Id}/harcamalar", new KartHarcamaYaz(Guid.NewGuid(), kart.Surum, tarih, aciklama, tutar, taksit, null, paylar));

    private static Task<KrediTakipDto> Kredi(HttpClient c, string ad, decimal cekilen, DateOnly cekim, DateOnly ilkTaksit, int sayi, decimal aylik, IReadOnlyList<int> kanallar) =>
        AltinTohum.Post<KrediTakipDto>(c, "/api/takip/krediler", new KrediTakipYaz(Guid.NewGuid(), ad, cekilen, cekim, ilkTaksit, sayi, aylik, kanallar));

    private static Task<AylikGiderSablonDto> Sablon(HttpClient c, string ad, string tur, decimal tutar, int gun, string dagilim, IReadOnlyList<KanalPayYaz> paylar, DateOnly gecerliAy) =>
        AltinTohum.Post<AylikGiderSablonDto>(c, "/api/aylik-giderler/sablonlar", new AylikGiderSablonYaz(Guid.NewGuid(), 0, ad, tur, tutar, gun, dagilim, paylar, gecerliAy));

    private static Task<AylikGiderSatirDto> AylikOde(HttpClient c, AylikGiderSablonDto sablon, DateOnly ay, DateOnly tarih) =>
        AltinTohum.Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{sablon.Id}/ode", new AylikGiderOdemeYaz(Guid.NewGuid(), sablon.Surum, ay.Year, ay.Month, tarih, BenzerOnay: true));

    private static HaftaKalemiDto Kalem(IEnumerable<HaftaKalemiDto> satirlar, string aciklama) => Assert.Single(satirlar, s => s.Aciklama == aciklama);

    /// <summary>Ödeneceklerin kendi içinde tutarlılığı: her satırda bütün sütunlar yanıtın sırasıyla, toplam = kanallar + kanal dışı; toplamlar
    /// satırların toplamı; bir kalem hem ödenen hem ödenecek değildir; uyarı yok.</summary>
    private static void Tutarli(HaftaAyrintisiDto hafta)
    {
        Assert.All(hafta.Odenecekler, s =>
        {
            Assert.Equal(hafta.Kanallar, s.Kanallar.Select(k => k.Kanal));
            Assert.Equal(s.Toplam, s.Kanallar.Sum(k => k.Tutar) + s.KanalDisi);
        });
        Assert.Equal(hafta.Kanallar, hafta.Toplamlar.Odenecek.Select(k => k.Kanal));
        for (var i = 0; i < hafta.Kanallar.Count; i++)
            Assert.Equal(hafta.Odenecekler.Sum(s => s.Kanallar[i].Tutar), hafta.Toplamlar.Odenecek[i].Tutar);
        Assert.Equal(hafta.Odenecekler.Sum(s => s.KanalDisi), hafta.Toplamlar.OdenecekKanalDisi);
        Assert.DoesNotContain(hafta.Odenecekler, s => hafta.Odenenler.Any(o => o.Aciklama == s.Aciklama && o.Tarih == s.Tarih));
        // Sağlam veride okunamayan kaynak yok (bozuk kayıt: RaporDayaniklilikTests).
        Assert.Null(hafta.Uyari);
    }

    [Fact]
    public async Task Acik_verilen_cek_vadesindeki_haftada_cekin_kanaliyla()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Cek(c, "D-2001", "Deneme Tedarik", 4_000m, Kasim(20), Mezat);
        await Cek(c, "S-11", "Deneme Mobilya", 1_500m, Kasim(26), Perakende, tur: CekTurleri.Senet);
        // Alınan çek tahsil edilir, ödenmez; ödenmiş verilen çek ödenenlerdedir.
        await Cek(c, "A-5", "Deneme Müşteri", 2_000m, Kasim(19), "", yon: CekYonleri.Alinan);
        var odenmis = await Cek(c, "D-2002", "Deneme Ambalaj", 800m, Kasim(21), Toptan);
        await CekHareketi(c, odenmis, CekHareketTurleri.Odeme, Kasim(17), 800m);

        var hafta = await Hafta(c, Bugun);

        var cek = Assert.Single(hafta.Odenecekler);
        Assert.Equal((Kasim(20), "Çek / Deneme Tedarik / D-2001", HaftaOdenecekTurleri.Cek, GiderTurleri.CekOdemesi, false, false, (string?)null),
            (cek.Tarih, cek.Aciklama, cek.Kaynak, cek.GiderTuru, cek.Gecikmis, cek.Otomatik, cek.Not));
        Assert.Equal(new[] { 4_000m, 0m, 0m }, Tutarlar(cek));
        Assert.Equal((0m, 4_000m), (cek.KanalDisi, cek.Toplam));
        Assert.Equal(new[] { 4_000m, 0m, 0m }, hafta.Toplamlar.Odenecek.Select(k => k.Tutar));
        var odeme = Assert.Single(hafta.Odenenler);
        Assert.Equal((Kasim(17), KasaHareketTurleri.Cek, 800m), (odeme.Tarih, odeme.Kaynak, odeme.Toplam));
        Tutarli(hafta);

        // Senet gelecek haftada, kendi adıyla ve kanalıyla; bu haftada yok.
        var gelecek = await Hafta(c, Kasim(25));
        Assert.Equal(HaftaDurumlari.Gelecek, gelecek.Durum);
        var senet = Assert.Single(gelecek.Odenecekler);
        Assert.Equal((Kasim(26), "Senet / Deneme Mobilya / S-11", HaftaOdenecekTurleri.Cek, false), (senet.Tarih, senet.Aciklama, senet.Kaynak, senet.Gecikmis));
        Assert.Equal(new[] { 0m, 1_500m, 0m }, Tutarlar(senet));
        Assert.Equal(new[] { 0m, 1_500m, 0m }, gelecek.Toplamlar.Odenecek.Select(k => k.Tutar));
        Tutarli(gelecek);
    }

    [Fact]
    public async Task Teminat_cek_sayilmaz()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Cek(c, "T-1", "Deneme Kiralama", 10_000m, Kasim(19), Mezat, teminat: true);
        await Cek(c, "D-3", "Deneme Kiralama", 700m, Kasim(19), Mezat);

        var hafta = await Hafta(c, Bugun);

        // Teminat çeki ödenecek borç değildir (panel toplamı gibi).
        var cek = Assert.Single(hafta.Odenecekler);
        Assert.Equal(("Çek / Deneme Kiralama / D-3", 700m), (cek.Aciklama, cek.Toplam));
        Assert.Equal(new[] { 700m, 0m, 0m }, hafta.Toplamlar.Odenecek.Select(k => k.Tutar));
    }

    [Fact]
    public async Task Karsiliksiz_verilen_cek_sayilir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var karsiliksiz = await Cek(c, "K-1", "Deneme Tedarik", 3_000m, Kasim(17), Toptan);
        karsiliksiz = await CekHareketi(c, karsiliksiz, CekHareketTurleri.Karsiliksiz, Bugun);
        var iade = await Cek(c, "K-2", "Deneme Tedarik", 900m, Kasim(19), Perakende);
        iade = await CekHareketi(c, iade, CekHareketTurleri.Iade, Bugun);
        Assert.Equal((CekDurumlari.Karsiliksiz, 3_000m), (karsiliksiz.Durum, karsiliksiz.Kalan));
        Assert.Equal((CekDurumlari.IadeEdildi, 0m), (iade.Durum, iade.Kalan));

        var hafta = await Hafta(c, Bugun);

        // Karşılıksız verilen çek hâlâ borçtur; vadesi bugünden önce geçtiği için gecikmiş. İade edilen çek borç değildir.
        var cek = Assert.Single(hafta.Odenecekler);
        Assert.Equal(("Çek / Deneme Tedarik / K-1", Kasim(17), true, 3_000m), (cek.Aciklama, cek.Tarih, cek.Gecikmis, cek.Toplam));
        Assert.Equal(new[] { 0m, 0m, 3_000m }, Tutarlar(cek));
        Tutarli(hafta);
    }

    [Fact]
    public async Task Kanalsiz_cek_kanal_disi()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var ortak = await Cek(c, "O-1", "Deneme Tedarik", 2_500m, Kasim(21), KanalEtiketleri.Ortak);
        Assert.Null(ortak.KanalId);

        var hafta = await Hafta(c, Bugun);

        // Kasası seçilmemiş (Ortak) çekin kanal payı uydurulmaz: tutar kanal dışıdır.
        var cek = Assert.Single(hafta.Odenecekler);
        Assert.Equal(new[] { 0m, 0m, 0m }, Tutarlar(cek));
        Assert.Equal((2_500m, 2_500m), (cek.KanalDisi, cek.Toplam));
        Assert.All(hafta.Toplamlar.Odenecek, k => Assert.Equal(0m, k.Tutar));
        Assert.Equal(2_500m, hafta.Toplamlar.OdenecekKanalDisi);
        Tutarli(hafta);
    }

    [Fact]
    public async Task Kismen_odenmis_cekte_kalan_tutar()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var cek = await Cek(c, "P-1", "Deneme Tedarik", 5_000m, Kasim(21), Toptan);
        cek = await CekHareketi(c, cek, CekHareketTurleri.Odeme, Kasim(16), 2_000m);
        Assert.Equal((CekDurumlari.KismenOdendi, 3_000m), (cek.Durum, cek.Kalan));

        var hafta = await Hafta(c, Bugun);

        // Ödenen kısım ödenenlerde, kalan ödeneceklerde: çekin tutarı bir kez.
        var kalan = Assert.Single(hafta.Odenecekler);
        Assert.Equal((3_000m, 0m), (kalan.Toplam, kalan.KanalDisi));
        Assert.Equal(new[] { 0m, 0m, 3_000m }, Tutarlar(kalan));
        var odeme = Assert.Single(hafta.Odenenler);
        Assert.Equal((Kasim(16), KasaHareketTurleri.Cek, 2_000m), (odeme.Tarih, odeme.Kaynak, odeme.Toplam));
        Assert.Equal(5_000m, hafta.Toplamlar.Odenen.Single(k => k.Kanal == Toptan).Tutar + hafta.Toplamlar.Odenecek.Single(k => k.Kanal == Toptan).Tutar);
        Tutarli(hafta);
    }

    [Fact]
    public async Task Kalanli_kart_ekstresi_son_odeme_haftasinda_harcama_paylariyla()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // Kesim 10, son ödeme 20: 3 Kasım'daki iki taksitli harcama 10 Kasım (son ödeme 20 Kasım) ve 10 Aralık (20 Aralık) ekstrelerinde.
        var kart = await Kart(c, "Deneme kartı", 10, 20);
        kart = await Harcama(c, kart, Kasim(3), "Deneme Ambalaj", 1_000m, [new(1, 600m), new(3, 400m)], taksit: 2);
        kart = await AltinTohum.Post<KartTakipDto>(c, $"/api/takip/kartlar/{kart.Id}/odemeler", new KartTakipOdemeYaz(Guid.NewGuid(), kart.Surum, Kasim(12), 250m));
        Assert.Equal(new[] { (Kasim(20), 250m), (Aralik(20), 500m) }, kart.Ekstreler.Where(e => e.Kalan > 0).Select(e => (e.SonOdemeTarihi, e.Kalan)));

        var hafta = await Hafta(c, Bugun);

        // Ekstre kalanı, harcamanın kanal paylarıyla: kalan borcun bu ekstreye düşen dilimi (250 TL'lik ödeme önce bu ekstreyi kapattı).
        var ekstre = Assert.Single(hafta.Odenecekler);
        Assert.Equal((Kasim(20), "Deneme kartı ekstresi", HaftaOdenecekTurleri.KartEkstresi, GiderTurleri.KartOdemesi, false, (string?)null),
            (ekstre.Tarih, ekstre.Aciklama, ekstre.Kaynak, ekstre.GiderTuru, ekstre.Gecikmis, ekstre.Not));
        Assert.Equal(new[] { 150m, 0m, 100m }, Tutarlar(ekstre));
        Assert.Equal((0m, 250m), (ekstre.KanalDisi, ekstre.Toplam));
        Tutarli(hafta);
        // Ödeme de aynı oranla ödenenlerdedir (önceki hafta).
        var odeme = Assert.Single((await Hafta(c, Kasim(12))).Odenenler);
        Assert.Equal((KasaHareketTurleri.KartOdemesi, 250m), (odeme.Kaynak, odeme.Toplam));
        Assert.Equal(new[] { 150m, 0m, 100m }, Tutarlar(odeme));

        // Sonraki ekstre (henüz kesilmedi) kendi haftasında; iki ekstrenin payları kartın kalan borç paylarına kuruşu kuruşuna eşit.
        var sonraki = Assert.Single((await Hafta(c, Aralik(20))).Odenecekler);
        Assert.Equal((Aralik(20), 500m, KesilmemisNotu), (sonraki.Tarih, sonraki.Toplam, sonraki.Not));
        Assert.Equal(new[] { 300m, 0m, 200m }, Tutarlar(sonraki));
        Assert.Equal(new[] { (1, 450m), (3, 300m) }, kart.KanalKartBorclari!.Select(p => (p.KanalId!.Value, p.Tutar)));
        Assert.Equal(new[] { 450m, 0m, 300m }, Tutarlar(ekstre).Zip(Tutarlar(sonraki), (a, b) => a + b));
    }

    [Fact]
    public async Task Kesilmemis_ekstre_notla_gorunur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // Kesim 19 (yarından sonra), son ödeme 22: 12 Kasım harcaması henüz kesilmemiş ekstrede. 15 Ekim harcaması 19 Ekim'de kesildi, 22 Ekim'de
        // ödenmeliydi.
        var kart = await Kart(c, "Deneme ikinci kart", 19, 22);
        kart = await Harcama(c, kart, Ekim(15), "Deneme Kargo", 350m, [new(1, 350m)]);
        await Harcama(c, kart, Kasim(12), "Deneme Kırtasiye", 800m, [new(2, 800m)]);

        var hafta = await Hafta(c, Bugun);

        Assert.Equal(new[] { (Ekim(22), true, (string?)null, 350m), (Kasim(22), false, KesilmemisNotu, 800m) },
            hafta.Odenecekler.Select(s => (s.Tarih, s.Gecikmis, s.Not, s.Toplam)));
        Assert.Equal(new[] { 0m, 800m, 0m }, Tutarlar(hafta.Odenecekler[1]));
        Assert.Equal(new[] { 350m, 0m, 0m }, Tutarlar(hafta.Odenecekler[0]));
        Tutarli(hafta);
    }

    [Fact]
    public async Task Kart_ekstresi_bir_kez_listelenir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // A: son ödeme bu haftanın pazartesi (16 Kasım, bugünden önce); B: son ödeme önceki hafta (11 Kasım).
        var a = await Kart(c, "Deneme kartı A", 6, 16);
        await Harcama(c, a, Ekim(8), "Deneme Ambalaj", 1_200m, [new(1, 1_200m)]);
        var b = await Kart(c, "Deneme kartı B", 1, 11);
        await Harcama(c, b, Ekim(10), "Deneme Kargo", 700m, [new(3, 700m)]);

        var hafta = await Hafta(c, Bugun);

        // Hem bu haftanın vadesi hem gecikmiş olan ekstre bir kez, gecikmiş işaretiyle; vadeye göre sıralı.
        Assert.Equal(new[] { ("Deneme kartı B ekstresi", Kasim(11), true, 700m), ("Deneme kartı A ekstresi", Kasim(16), true, 1_200m) },
            hafta.Odenecekler.Select(s => (s.Aciklama, s.Tarih, s.Gecikmis, s.Toplam)));
        Assert.Equal(new[] { 1_200m, 0m, 700m }, hafta.Toplamlar.Odenecek.Select(k => k.Tutar));
        Tutarli(hafta);
        // Geçmiş haftada ödenecek yok; gelecek haftada gecikmiş gösterilmez.
        Assert.Empty((await Hafta(c, Kasim(11))).Odenecekler);
        Assert.Empty((await Hafta(c, Kasim(25))).Odenecekler);
    }

    [Fact]
    public async Task Bugunden_onceki_taksit_odenende_sonraki_odenecekte()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // Aynı haftada iki taksit: 16 Kasım'daki tarihinde kendiliğinden işlendi; 20 Kasım'daki bekliyor.
        await Kredi(c, "Deneme kredisi A", 6_000m, Ekim(16), Kasim(16), 6, 1_000m, [1, 2]);
        var b = await Kredi(c, "Deneme kredisi B", 4_500m, Ekim(20), Kasim(20), 5, 900m, [3]);

        var hafta = await Hafta(c, Bugun);

        var islenen = Assert.Single(hafta.Odenenler);
        Assert.Equal(("Deneme kredisi A / 1. taksit", Kasim(16), KasaHareketTurleri.KrediTaksidi, true), (islenen.Aciklama, islenen.Tarih, islenen.Kaynak, islenen.Otomatik));
        Assert.Equal(new[] { 500m, 500m, 0m }, Tutarlar(islenen));
        var bekleyen = Assert.Single(hafta.Odenecekler);
        Assert.Equal(("Deneme kredisi B / 1. taksit", Kasim(20), HaftaOdenecekTurleri.KrediTaksidi, GiderTurleri.KrediTaksidi, true, false, 900m),
            (bekleyen.Aciklama, bekleyen.Tarih, bekleyen.Kaynak, bekleyen.GiderTuru, bekleyen.Otomatik, bekleyen.Gecikmis, bekleyen.Toplam));
        Assert.Equal(new[] { 0m, 0m, 900m }, Tutarlar(bekleyen));
        Tutarli(hafta);

        // Saklanan dağılımı olmayan taksidin payı uydurulmaz: kanal dışı.
        var ikinci = b.Taksitler.Single(t => t.No == 2);
        using (var scope = f.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<KasaDbContext>().TakipKrediTaksitler.Where(t => t.Id == ikinci.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.DagilimJson, "[]"), Ct);
        var aralik = await Hafta(c, Aralik(18));
        Assert.Equal(new[] { ("Deneme kredisi A / 2. taksit", 1_000m, 0m), ("Deneme kredisi B / 2. taksit", 900m, 900m) },
            aralik.Odenecekler.Select(s => (s.Aciklama, s.Toplam, s.KanalDisi)));
        Assert.Equal(new[] { 0m, 0m, 0m }, Tutarlar(aralik.Odenecekler[1]));
        Tutarli(aralik);
    }

    [Fact]
    public async Task Planlanmis_aylik_gider_odenecek_odeninca_odenenlere_gecer()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var kira = await Sablon(c, "Depo kirası", "Kira", 1_000m, 20, DagilimBicimleri.Ozel, [new(1, 700m), new(3, 300m)], Kasim(1));
        await Sablon(c, "Muhasebe ücreti", "Diger", 500m, 21, DagilimBicimleri.Genel, [], Kasim(1));

        var once = await Hafta(c, Bugun);

        Assert.Equal(new (string, DateOnly, string?, decimal)[] { ("Depo kirası", Kasim(20), GiderTurleri.KiraAidat, 1_000m), ("Muhasebe ücreti", Kasim(21), GiderTurleri.Diger, 500m) },
            once.Odenecekler.Select(s => (s.Aciklama, s.Tarih, s.GiderTuru, s.Toplam)));
        Assert.All(once.Odenecekler, s => Assert.Equal((HaftaOdenecekTurleri.AylikGider, false), (s.Kaynak, s.Gecikmis)));
        Assert.Equal(new[] { 700m, 0m, 300m }, Tutarlar(once.Odenecekler[0]));
        // Genel dağılımlı aylık gider kanal dışıdır.
        Assert.Equal(new[] { 0m, 0m, 0m }, Tutarlar(once.Odenecekler[1]));
        Assert.Equal(500m, once.Odenecekler[1].KanalDisi);
        Assert.Empty(once.Odenenler);
        Tutarli(once);

        await AylikOde(c, kira, Kasim(1), Bugun);
        var sonra = await Hafta(c, Bugun);

        // Ödenen plan ödeneceklerden düşer, aynı paylarla ödenenlerde görünür.
        Assert.Equal(new[] { "Muhasebe ücreti" }, sonra.Odenecekler.Select(s => s.Aciklama));
        var odenen = Assert.Single(sonra.Odenenler);
        Assert.Equal(("Depo kirası", Bugun, KasaHareketTurleri.AylikGider, 1_000m), (odenen.Aciklama, odenen.Tarih, odenen.Kaynak, odenen.Toplam));
        Assert.Equal(new[] { 700m, 0m, 300m }, Tutarlar(odenen));
        Tutarli(sonra);
        // Aralık planı ödenmedi: kendi haftasında.
        Assert.Equal(new[] { ("Depo kirası", Aralik(20)) }, (await Hafta(c, Aralik(20))).Odenecekler.Select(s => (s.Aciklama, s.Tarih)));
    }

    [Fact]
    public async Task Ileri_tarihli_gider_odenecek_sayilir_iki_kez_dusulmez()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Gelir(c, Kasim(16), Mezat, 3_000m);
        await Gider(c, Kasim(17), "Deneme Market", 400m, Mezat);
        // Bugünden sonraya elle girilmiş giderler: tek kanallı, Ortak, sabit gider; biri gelecek haftada.
        await Gider(c, Kasim(20), "Deneme Nakliyat", 600m, Mezat, giderTuru: GiderTurleri.KargoNakliye);
        await Gider(c, Kasim(21), "Ortak temizlik", 300m, KanalEtiketleri.Ortak);
        await Gider(c, Kasim(19), "Elektrik", 200m, Toptan, GiderTipi.SabitGider);
        await Gider(c, Kasim(25), "Gelecek hafta gideri", 800m, Perakende);

        var hafta = await Hafta(c, Bugun);

        Assert.Equal(new[] { "Deneme Market" }, hafta.Odenenler.Select(s => s.Aciklama));
        Assert.Equal(new[] { ("Elektrik", Kasim(19), 200m, 200m), ("Deneme Nakliyat", Kasim(20), 0m, 600m), ("Ortak temizlik", Kasim(21), 300m, 300m) },
            hafta.Odenecekler.Select(s => (s.Aciklama, s.Tarih, s.KanalDisi, s.Toplam)));
        Assert.All(hafta.Odenecekler, s => Assert.Equal((HaftaOdenecekTurleri.IleriTarihliGider, false, false), (s.Kaynak, s.Otomatik, s.Gecikmis)));
        Assert.Equal(GiderTurleri.KargoNakliye, Kalem(hafta.Odenecekler, "Deneme Nakliyat").GiderTuru);
        Assert.Equal(new[] { 600m, 0m, 0m }, Tutarlar(Kalem(hafta.Odenecekler, "Deneme Nakliyat")));
        Tutarli(hafta);

        // Özet bugüne kadardır; tahmin ileri tarihli giderleri bir kez düşer: haftalık raporun (ileri tarihli kayıtları da sayan) aynı
        // haftasının devriyle birebir aynı.
        var ozet = hafta.Ozet!;
        Assert.Equal(52_600m, ozet.KasaDevir);
        var tahmin = hafta.Tahmin!;
        Assert.Equal((500m, 51_500m), (tahmin.KanalDisi, tahmin.GenelKasa));
        Assert.Equal(new[] { 2_000m, 0m, 0m }, tahmin.Kanallar.Select(k => k.Tutar));
        var rapor = (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(16));
        Assert.Equal(rapor.KasaDevir, tahmin.GenelKasa);
        Assert.Equal(rapor.Kanallar.Where(k => hafta.Kanallar.Contains(k.Kanal)).Select(k => (k.Kanal, k.Devir)), tahmin.Kanallar.Select(k => (k.Kanal, k.Tutar)));

        var gelecek = await Hafta(c, Kasim(25));
        var sonraki = Assert.Single(gelecek.Odenecekler);
        Assert.Equal(("Gelecek hafta gideri", HaftaOdenecekTurleri.IleriTarihliGider, 800m), (sonraki.Aciklama, sonraki.Kaynak, sonraki.Toplam));
        Assert.Equal(new[] { 0m, 800m, 0m }, Tutarlar(sonraki));
        Assert.Null(gelecek.Tahmin);
    }

    /// <summary>Saat 20 Ekim'deyken Ekim'den geçerli aylık gider şablonu kurulur (şablon cari aydan önce geçerli olamaz), sonra saat 18 Kasım'a
    /// ilerletilir. Ekim (15 Ekim) ve Kasım (15 Kasım) planları ödenmedi.</summary>
    private static async Task EkimPlaniKur(HttpClient c, SabitSaat saat)
    {
        await Sablon(c, "Depo kirası", "Kira", 1_000m, 15, DagilimBicimleri.Ozel, [new(1, 1_000m)], Ekim(1));
        saat.Ayarla(Bugun);
    }

    [Fact]
    public async Task Gecikmis_cek_ve_aylik_gider_bu_haftada_gecmis_haftada_degil()
    {
        var saat = new SabitSaat(Ekim(20));
        await using var f = new KasaWebFactory { Saat = saat };
        using var c = await Editor(f);
        await EkimPlaniKur(c, saat);
        await Cek(c, "G-1", "Deneme Tedarik", 2_000m, Kasim(10), Mezat);

        var hafta = await Hafta(c, Bugun);

        // Vadesi bu haftadan önce geçmiş açık çek ve kapatılmamış ayların ödenmemiş planları bu haftada gecikmiş; vadeye göre.
        Assert.Equal(new[] { ("Depo kirası", Ekim(15)), ("Çek / Deneme Tedarik / G-1", Kasim(10)), ("Depo kirası", Kasim(15)) },
            hafta.Odenecekler.Select(s => (s.Aciklama, s.Tarih)));
        Assert.All(hafta.Odenecekler, s => Assert.True(s.Gecikmis));
        Assert.Equal(new[] { 4_000m, 0m, 0m }, hafta.Toplamlar.Odenecek.Select(k => k.Tutar));
        Tutarli(hafta);
        // Geçmiş haftaların ayrıntısında ödenecek yok; gelecek haftada gecikmiş gösterilmez.
        foreach (var gun in new[] { Kasim(10), Kasim(15), Ekim(15) })
        {
            var gecmis = await Hafta(c, gun);
            Assert.Equal(HaftaDurumlari.Gecmis, gecmis.Durum);
            Assert.Empty(gecmis.Odenecekler);
            Assert.All(gecmis.Toplamlar.Odenecek, k => Assert.Equal(0m, k.Tutar));
        }
        Assert.Empty((await Hafta(c, Kasim(25))).Odenecekler);
    }

    [Fact]
    public async Task Kapatilmis_ayin_plani_gecikmis_sayilmaz()
    {
        var saat = new SabitSaat(Ekim(20));
        await using var f = new KasaWebFactory { Saat = saat };
        using var c = await Editor(f);
        await EkimPlaniKur(c, saat);
        Assert.Equal(new[] { Ekim(15), Kasim(15) }, (await Hafta(c, Bugun)).Odenecekler.Select(s => s.Tarih));

        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", Ct))!;
        await AltinTohum.Post<AyKilidiDto>(c, "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, 2026, 10, "Ay tamamlandı"));
        var hafta = await Hafta(c, Bugun);

        // Kapatılmış Ekim'in planı artık ödenemez: gecikmiş sayılmaz; Kasım'ınki sayılır.
        var kalan = Assert.Single(hafta.Odenecekler);
        Assert.Equal(("Depo kirası", Kasim(15), true), (kalan.Aciklama, kalan.Tarih, kalan.Gecikmis));
    }

    [Fact]
    public async Task Ay_sonunda_kesilen_haftada_odenecekler_dogru_donemde()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        // 29 Kasım pazar: 23–29 Kasım dönemi; 30 Kasım pazartesi tek günlük dönem; 1 Aralık yeni dönem.
        await Gider(c, Kasim(29), "Hafta sonu gideri", 250m, Perakende);
        await Cek(c, "M-1", "Deneme Tedarik", 1_000m, Kasim(30), Mezat);
        await Sablon(c, "Ay sonu ödemesi", "Diger", 400m, 31, DagilimBicimleri.Genel, [], Kasim(1));
        await Kredi(c, "Deneme kredisi C", 2_400m, Kasim(2), Aralik(1), 3, 800m, [3]);

        var pazar = await Hafta(c, Kasim(27));
        var aySonu = await Hafta(c, Kasim(30));
        var aralik = await Hafta(c, Aralik(1));

        Assert.Equal((Kasim(23), Kasim(29)), (pazar.Baslangic, pazar.Bitis));
        Assert.Equal(new[] { ("Hafta sonu gideri", Kasim(29)) }, pazar.Odenecekler.Select(s => (s.Aciklama, s.Tarih)));
        Assert.Equal((Kasim(30), Kasim(30)), (aySonu.Baslangic, aySonu.Bitis));
        // Aynı vadede tutar büyükten küçüğe; 31. gün planı Kasım'da ayın son gününe düşer.
        Assert.Equal(new[] { ("Çek / Deneme Tedarik / M-1", Kasim(30)), ("Ay sonu ödemesi", Kasim(30)) }, aySonu.Odenecekler.Select(s => (s.Aciklama, s.Tarih)));
        Assert.Equal((Aralik(1), Aralik(6)), (aralik.Baslangic, aralik.Bitis));
        Assert.Equal(new[] { ("Deneme kredisi C / 1. taksit", Aralik(1)) }, aralik.Odenecekler.Select(s => (s.Aciklama, s.Tarih)));
        foreach (var hafta in new[] { pazar, aySonu, aralik })
        {
            Assert.All(hafta.Odenecekler, s => Assert.True(s.Tarih >= hafta.Baslangic && s.Tarih <= hafta.Bitis));
            Tutarli(hafta);
        }
    }

    [Fact]
    public async Task Tahmini_hafta_sonu_devirden_kalan_odenecekler_dusulerek()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Gelir(c, Kasim(16), Mezat, 5_000m);
        await Gelir(c, Kasim(16), Perakende, 2_000m);
        await Gider(c, Kasim(17), "Deneme Market", 300m, Toptan);
        await Cek(c, "D-1", "Deneme Tedarik", 1_500m, Kasim(20), Mezat);
        await Cek(c, "O-2", "Deneme Tedarik", 400m, Kasim(19), KanalEtiketleri.Ortak);
        await Cek(c, "G-2", "Deneme Tedarik", 700m, Kasim(12), Perakende);
        await Gider(c, Kasim(21), "Deneme Nakliyat", 250m, Toptan);

        var hafta = await Hafta(c, Bugun);

        var ozet = hafta.Ozet!;
        Assert.Equal(new[] { 5_000m, 2_000m, -300m }, ozet.Kanallar.Select(k => k.Devir));
        Assert.Equal(56_700m, ozet.KasaDevir);
        Assert.Equal(new[] { 1_500m, 700m, 250m }, hafta.Toplamlar.Odenecek.Select(k => k.Tutar));
        Assert.Equal(400m, hafta.Toplamlar.OdenecekKanalDisi);
        // Kanal başına: şu anki devir − kalan ödeneceklerin o kanala düşen payı (gecikmiş dahil); kanal dışı ayrı; genel kasa: devir − bütün
        // ödenecekler. Gelir tahmini yok.
        var tahmin = hafta.Tahmin!;
        Assert.Equal(hafta.Kanallar, tahmin.Kanallar.Select(k => k.Kanal));
        Assert.Equal(new[] { 3_500m, 1_300m, -550m }, tahmin.Kanallar.Select(k => k.Tutar));
        Assert.Equal((400m, 53_850m), (tahmin.KanalDisi, tahmin.GenelKasa));
        for (var i = 0; i < hafta.Kanallar.Count; i++)
            Assert.Equal(ozet.Kanallar.Single(k => k.Kanal == hafta.Kanallar[i]).Devir - hafta.Toplamlar.Odenecek[i].Tutar, tahmin.Kanallar[i].Tutar);
        Assert.Equal(ozet.KasaDevir - hafta.Odenecekler.Sum(s => s.Toplam), tahmin.GenelKasa);
        Tutarli(hafta);

        // Yalnız içinde bulunulan hafta: geçmişte ve gelecekte tahmin yok.
        Assert.Null((await Hafta(c, Kasim(12))).Tahmin);
        Assert.Null((await Hafta(c, Kasim(25))).Tahmin);
    }

    [Fact]
    public async Task Aylik_gider_ucu_davranisi_degismedi()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var kira = await Sablon(c, "Depo kirası", "Kira", 1_000m, 5, DagilimBicimleri.Ozel, [new(1, 600m), new(2, 400m)], Kasim(1));
        await Sablon(c, "Muhasebe ücreti", "Diger", 500m, 20, DagilimBicimleri.Genel, [], Kasim(1));
        var abonelik = await Sablon(c, "Eski abonelik", "Fatura", 120m, 10, DagilimBicimleri.Esit, [new(1, 0m), new(2, 0m), new(3, 0m)], Kasim(1));
        var yemek = await Sablon(c, "Personel yemeği", "Maas", 300m, 12, DagilimBicimleri.Ozel, [new(3, 300m)], Kasim(1));
        await AylikOde(c, kira, Kasim(1), Kasim(6));
        var iptal = await AylikOde(c, yemek, Kasim(1), Kasim(12));
        await AltinTohum.Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/odemeler/{iptal.OdemeId}/iptal", new AylikGiderIptalYaz(Guid.NewGuid(), "Yanlış girildi"));
        // Pasife alınan ödenmemiş şablon ayın satırlarında yok.
        await AltinTohum.Put<AylikGiderSablonDto>(c, $"/api/aylik-giderler/sablonlar/{abonelik.Id}",
            new AylikGiderSablonYaz(Guid.NewGuid(), abonelik.Surum, "Eski abonelik", "Fatura", 120m, 10, DagilimBicimleri.Esit, [new(1, 0m), new(2, 0m), new(3, 0m)], Kasim(1), Aktif: false));

        var ay = (await c.GetFromJsonAsync<AylikGiderAyDto>("/api/aylik-giderler?yil=2026&ay=11", Ct))!;

        Assert.Equal(new[] { ("Depo kirası", Kasim(5), AylikGiderDurumlari.Odendi), ("Personel yemeği", Kasim(12), AylikGiderDurumlari.Planlandi),
            ("Muhasebe ücreti", Kasim(20), AylikGiderDurumlari.Planlandi) }, ay.Kayitlar.Select(s => (s.Ad, s.PlanlananTarih, s.Durum)));
        Assert.Equal((1_800m, 1_000m), (ay.PlanlananToplam, ay.OdenenToplam));
        Assert.Equal((Kasim(6), (int?)null), (ay.Kayitlar[0].OdemeTarihi, ay.Kayitlar[1].OdemeId));
        Assert.Equal(new[] { (1, 600m), (2, 400m) }, ay.Kayitlar[0].Dagilimlar.Select(p => (p.KanalId!.Value, p.Tutar)));
        var iptalSatiri = Assert.Single(ay.Iptaller);
        Assert.Equal(("Personel yemeği", AylikGiderDurumlari.Iptal, "Yanlış girildi"), (iptalSatiri.Ad, iptalSatiri.Durum, iptalSatiri.IptalAciklamasi));
        // Uç ayın satırlarını haftanın ayrıntısıyla aynı yöntemden okur: alan alan aynı.
        using var scope = f.Services.CreateScope();
        var satirlar = AylikGiderEndpoints.AySatirlari(scope.ServiceProvider.GetRequiredService<KasaDbContext>(), 2026, 11);
        Assert.Equal(JsonSerializer.Serialize(ay.Kayitlar, JsonSerializerOptions.Web), JsonSerializer.Serialize(satirlar, JsonSerializerOptions.Web));
    }
}
