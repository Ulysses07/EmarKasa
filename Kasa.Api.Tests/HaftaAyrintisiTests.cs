using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Core;
using Kasa.Core.Kodlar;

namespace Kasa.Api.Tests;

/// <summary>
/// Haftanın ayrıntısı ucu (docs/specs/2026-12-03-haftanin-ayrintisi.md "API"): GET /api/rapor/hafta?tarih= verilen günü içeren dönemin
/// (DonemUretici: pazartesi–pazar, ay sonunda kesilir) özeti ve ödenenleri. Değişmez: her kanalın ödenen sütun toplamı aynı dönemin bugünle
/// sınırlı haftalık Giden'idir; kanal + kanal dışı toplamı ToplamGiden'dir. Ödenenler ve özet Kasa kontrolü dökümüyle aynı sınırda (bugün)
/// durur. Tutarlar, adlar ve kişiler uydurmadır. Testlerin "bugün"ü 18 Kasım 2026 çarşamba; takip başlangıcı 7 Ekim 2026 çarşamba.
/// </summary>
public class HaftaAyrintisiTests
{
    internal static readonly DateOnly Bugun = new(2026, 11, 18);
    internal static readonly DateOnly Baslangic = new(2026, 10, 7);
    internal const string Mezat = "MEZAT", Perakende = "PERAKENDE", Toptan = "TOPTAN";
    internal static readonly string[] Kanallar = [Mezat, Perakende, Toptan];
    internal static DateOnly Kasim(int gun) => new(2026, 11, gun);
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static string Gun(DateOnly tarih) => tarih.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static async Task<HttpClient> Editor(KasaWebFactory f)
    {
        var c = await f.EditorClientAsync();
        (await c.PutAsJsonAsync("/api/ayarlar", new { takipBaslangic = Baslangic, kasaAcilisDevri = 50_000m }, Ct)).EnsureSuccessStatusCode();
        return c;
    }

    internal static async Task<HaftaAyrintisiDto> Hafta(HttpClient c, DateOnly tarih)
    {
        var r = await c.GetAsync("/api/rapor/hafta?tarih=" + Gun(tarih), Ct);
        Assert.True(r.IsSuccessStatusCode, $"{Gun(tarih)}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync(Ct)}");
        return (await r.Content.ReadFromJsonAsync<HaftaAyrintisiDto>(Ct))!;
    }

    internal static async Task<List<HaftalikOzet>> Haftalik(HttpClient c) =>
        (await c.GetFromJsonAsync<List<HaftalikOzet>>("/api/rapor/haftalik", Ct))!;

    internal static async Task Gider(HttpClient c, DateOnly tarih, string cari, decimal tutar, string kanal, GiderTipi tip = GiderTipi.Cari, string? giderTuru = null)
    {
        var r = await c.PostAsJsonAsync("/api/islemler", new IslemYazDto(tarih, cari, tutar, kanal, tip, GiderTuru: giderTuru), Ct);
        Assert.True(r.IsSuccessStatusCode, $"POST /api/islemler {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync(Ct)}");
    }

    internal static async Task Gelir(HttpClient c, DateOnly donem, string kanal, decimal tutar) =>
        (await c.PutAsJsonAsync("/api/gelenler", new GelenUpsertDto(donem, kanal, tutar), Ct)).EnsureSuccessStatusCode();

    /// <summary>
    /// 2–8 Kasım haftası (geçmiş): tek kanallı elle gider (MEZAT 1.250), çok kanallı elle gider (onaylı alışın ödemesi, MEZAT 600 +
    /// PERAKENDE 400), iade (PERAKENDE −150), Ortak gider (300), sabit gider (TOPTAN 450), aylık gider ödemesi (eşit, 3 × 1.000), takipli
    /// kart ödemesi (açılış borcu payları MEZAT 1.200 + TOPTAN 800), işlenmiş takipli kredi taksidi (PERAKENDE 500 + TOPTAN 500) ve verilen
    /// çek ödemesi (MEZAT 2.500); dönem geliri MEZAT 5.000. Haftanın dışında birer gider (1 ve 9 Kasım).
    /// </summary>
    private static async Task GecmisHaftayiKur(HttpClient c)
    {
        await Gelir(c, Kasim(2), Mezat, 5_000m);
        await Gider(c, Kasim(1), "Hafta öncesi gider", 200m, Toptan);
        await Gider(c, Kasim(9), "Hafta sonrası gider", 700m, Mezat);

        await Gider(c, Kasim(3), "Deneme Nakliyat", 1_250m, Mezat, giderTuru: GiderTurleri.KargoNakliye);
        var alis = await AltinTohum.Post<AlisDto>(c, "/api/alis", new AlisYaz(0, Kasim(2), "Deneme Toptancı", null, [new("Mal", 1_000m, [new(1, 600m), new(2, 400m)])]));
        alis = await AltinTohum.Post<AlisDto>(c, $"/api/alis/{alis.Id}/gonder", new AlisDurumYaz(alis.Surum));
        alis = await AltinTohum.Post<AlisDto>(c, $"/api/alis/{alis.Id}/onayla", new AlisDurumYaz(alis.Surum, "Uygun"));
        await AltinTohum.Post<AlisDto>(c, $"/api/alis/{alis.Id}/odemeler", new AlisOdemeYaz(alis.Surum, Guid.NewGuid(), Kasim(4), 1_000m));
        await Gider(c, Kasim(4), "Deneme İade", -150m, Perakende);
        await Gider(c, Kasim(5), "Ortak temizlik", 300m, KanalEtiketleri.Ortak);
        await Gider(c, Kasim(5), "Elektrik", 450m, Toptan, GiderTipi.SabitGider);

        var sablon = await AltinTohum.Post<AylikGiderSablonDto>(c, "/api/aylik-giderler/sablonlar",
            new AylikGiderSablonYaz(Guid.NewGuid(), 0, "Depo kirası", "Kira", 3_000m, 6, DagilimBicimleri.Esit, [new(1, 0), new(2, 0), new(3, 0)], new(2026, 11, 1)));
        await AltinTohum.Post<AylikGiderSatirDto>(c, $"/api/aylik-giderler/{sablon.Id}/ode", new AylikGiderOdemeYaz(Guid.NewGuid(), sablon.Surum, 2026, 11, Kasim(6), "Kasım kirası"));

        var kart = await AltinTohum.Post<KartTakipDto>(c, "/api/takip/kartlar",
            new KartTakipYaz(Guid.NewGuid(), 0, "Deneme kartı", 50_000m, 20, 5, Baslangic, 2_000m, [new(1, 1_200m), new(3, 800m)]));
        await AltinTohum.Post<KartTakipDto>(c, $"/api/takip/kartlar/{kart.Id}/odemeler", new KartTakipOdemeYaz(Guid.NewGuid(), kart.Surum, Kasim(6), 2_000m));

        await AltinTohum.Post<KrediTakipDto>(c, "/api/takip/krediler", new KrediTakipYaz(Guid.NewGuid(), "Deneme kredisi", 10_000m, new(2026, 10, 8), Kasim(7), 6, 1_000m, [2, 3]));

        var cek = await AltinTohum.Post<CekDto>(c, "/api/takip/cekler", new CekYaz(Guid.NewGuid(), 0, CekTurleri.Cek, CekYonleri.Verilen, "D-1001", "Deneme Bankası",
            "Deneme Tedarik", 2_500m, Kasim(8), Mezat, false, null, null));
        await AltinTohum.Post<CekDto>(c, $"/api/takip/cekler/{cek.Id}/hareketler", new CekHareketYaz(Guid.NewGuid(), cek.Surum, CekHareketTurleri.Odeme, Kasim(8), 2_500m, null, null, null));
    }

    internal static decimal[] Tutarlar(HaftaKalemiDto s) => s.Kanallar.Select(k => k.Tutar).ToArray();

    /// <summary>Ödenenlerin her kanal sütunu dönemin Giden'i, kanal + kanal dışı ToplamGiden; satırlar ve toplamlar kendi içinde tutarlı.</summary>
    private static void SutunlarRaporlaAyni(HaftaAyrintisiDto hafta, HaftalikOzet rapor)
    {
        foreach (var kanal in rapor.Kanallar.Where(k => hafta.Kanallar.Contains(k.Kanal)))
        {
            Assert.Equal(kanal.Giden, hafta.Odenenler.Sum(s => s.Kanallar.Single(k => k.Kanal == kanal.Kanal).Tutar));
            Assert.Equal(kanal.Giden, hafta.Toplamlar.Odenen.Single(k => k.Kanal == kanal.Kanal).Tutar);
        }
        Assert.All(rapor.Kanallar.Where(k => !hafta.Kanallar.Contains(k.Kanal)), k => Assert.Equal(0m, k.Giden));
        Assert.Equal(rapor.ToplamGiden, hafta.Odenenler.Sum(s => s.Toplam));
        Assert.Equal(rapor.ToplamGiden, hafta.Toplamlar.Odenen.Sum(k => k.Tutar) + hafta.Toplamlar.OdenenKanalDisi);
        Assert.Equal(hafta.Odenenler.Sum(s => s.KanalDisi), hafta.Toplamlar.OdenenKanalDisi);
        Assert.Equal(hafta.Kanallar, hafta.Toplamlar.Odenen.Select(k => k.Kanal));
        Assert.All(hafta.Odenenler, s =>
        {
            Assert.Equal(hafta.Kanallar, s.Kanallar.Select(k => k.Kanal));
            Assert.Equal(s.Toplam, s.Kanallar.Sum(k => k.Tutar) + s.KanalDisi);
            Assert.False(s.Gecikmis);
        });
        // Bu yardımcı yalnız geçmiş haftalar içindir: geçmiş haftada ödenecek ve tahmin yok, toplamların ödenecek kısmı sıfır.
        Assert.Equal(HaftaDurumlari.Gecmis, hafta.Durum);
        Assert.Empty(hafta.Odenecekler);
        Assert.Null(hafta.Tahmin);
        Assert.Equal(hafta.Kanallar, hafta.Toplamlar.Odenecek.Select(k => k.Kanal));
        Assert.All(hafta.Toplamlar.Odenecek, k => Assert.Equal(0m, k.Tutar));
        Assert.Equal(0m, hafta.Toplamlar.OdenecekKanalDisi);
    }

    private static void OzetRaporlaAyni(HaftaOzetiDto? ozet, HaftalikOzet rapor)
    {
        Assert.NotNull(ozet);
        Assert.Equal(rapor.Kanallar, ozet.Kanallar);
        Assert.Equal((rapor.ToplamGelen, rapor.ToplamGiden, rapor.KasaSonucu, rapor.KasaDevir), (ozet.ToplamGelen, ozet.ToplamGiden, ozet.KasaSonucu, ozet.KasaDevir));
    }

    [Fact]
    public async Task Gecmis_haftanin_odenen_sutunlari_haftalik_raporun_gideriyle_ayni()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await GecmisHaftayiKur(c);

        var hafta = await Hafta(c, Kasim(5));
        var rapor = (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(2));

        Assert.Equal((Kasim(2), Kasim(8), HaftaDurumlari.Gecmis), (hafta.Baslangic, hafta.Bitis, hafta.Durum));
        Assert.Equal(Kasim(8), rapor.Donem.End);
        Assert.Equal(Kanallar, hafta.Kanallar);
        OzetRaporlaAyni(hafta.Ozet, rapor);
        SutunlarRaporlaAyni(hafta, rapor);
        // Rakamlar elle de: MEZAT 1.250 + 600 + 1.000 + 1.200 + 2.500; PERAKENDE 400 − 150 + 1.000 + 500; TOPTAN 1.000 + 800 + 500;
        // kanal dışı Ortak 300 + sabit gider 450.
        Assert.Equal(new[] { 6_550m, 1_750m, 2_300m }, rapor.Kanallar.Select(k => k.Giden));
        Assert.Equal(11_350m, rapor.ToplamGiden);
        Assert.Equal(750m, hafta.Toplamlar.OdenenKanalDisi);

        // Sıra: tarih, aynı günde toplam büyükten. Kaynak döküm türüdür; kredi taksidi kendiliğinden işlenir.
        Assert.Equal(new[] { Kasim(3), Kasim(4), Kasim(4), Kasim(5), Kasim(5), Kasim(6), Kasim(6), Kasim(7), Kasim(8) }, hafta.Odenenler.Select(s => s.Tarih));
        Assert.Equal(new[] { 1_250m, 1_000m, -150m, 450m, 300m, 3_000m, 2_000m, 1_000m, 2_500m }, hafta.Odenenler.Select(s => s.Toplam));
        Assert.Equal(new[] { KasaHareketTurleri.Gider, KasaHareketTurleri.Gider, KasaHareketTurleri.Gider, KasaHareketTurleri.SabitGider, KasaHareketTurleri.Gider,
            KasaHareketTurleri.AylikGider, KasaHareketTurleri.KartOdemesi, KasaHareketTurleri.KrediTaksidi, KasaHareketTurleri.Cek }, hafta.Odenenler.Select(s => s.Kaynak));
        Assert.Equal(new[] { false, false, false, false, false, false, false, true, false }, hafta.Odenenler.Select(s => s.Otomatik));
        Assert.Equal(GiderTurleri.KargoNakliye, hafta.Odenenler[0].GiderTuru);
        Assert.Equal(new[] { GiderTurleri.KartOdemesi, GiderTurleri.KrediTaksidi, GiderTurleri.CekOdemesi }, hafta.Odenenler.Skip(6).Select(s => s.GiderTuru));
        Assert.All(hafta.Odenenler, s => Assert.Null(s.Not));

        // Açıklama, tür ve tutar Kasa kontrolü dökümünün aynısı: aynı kaynağın döküm satırları bir ödenen satırıdır.
        var dokum = (await c.GetFromJsonAsync<KasaHareketleriDto>($"/api/kasa-hareketleri?baslangic={Gun(Kasim(2))}&bitis={Gun(Kasim(8))}", Ct))!;
        var giderler = dokum.Hareketler.Where(h => h.Tur is not (KasaHareketTurleri.Gelir or KasaHareketTurleri.EkstreGeliri or KasaHareketTurleri.EkGelir or KasaHareketTurleri.KrediCekimi))
            .GroupBy(h => (h.KaynakAnahtari, h.EtkiTarihi)).ToList();
        Assert.Equal(giderler.Count, hafta.Odenenler.Count);
        Assert.All(hafta.Odenenler, s => Assert.Contains(giderler, g => g.Key.EtkiTarihi == s.Tarih && g.First().Aciklama == s.Aciklama && g.First().Tur == s.Kaynak
            && g.First().Otomatik == s.Otomatik && -g.Sum(h => h.GenelKasaEtkisi) == s.Toplam));
    }

    [Fact]
    public async Task Ayni_kaynagin_kanal_paylari_tek_satirda()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await GecmisHaftayiKur(c);

        var hafta = await Hafta(c, Kasim(2));

        HaftaKalemiDto Tek(string kaynak, DateOnly tarih, decimal toplam) => Assert.Single(hafta.Odenenler, s => s.Kaynak == kaynak && s.Tarih == tarih && s.Toplam == toplam);
        // Onaylı alışın ödemesi: kalem dağılımıyla iki kanala.
        var alis = Tek(KasaHareketTurleri.Gider, Kasim(4), 1_000m);
        Assert.Equal(new[] { 600m, 400m, 0m }, Tutarlar(alis));
        // Aylık gider: eşit dağılım üç kanala.
        var kira = Tek(KasaHareketTurleri.AylikGider, Kasim(6), 3_000m);
        Assert.Equal(new[] { 1_000m, 1_000m, 1_000m }, Tutarlar(kira));
        Assert.Equal("Depo kirası · Kasım kirası", kira.Aciklama);
        // Kart ödemesi: açılış borcunun payları.
        var kart = Tek(KasaHareketTurleri.KartOdemesi, Kasim(6), 2_000m);
        Assert.Equal(new[] { 1_200m, 0m, 800m }, Tutarlar(kart));
        // Kredi taksidi: kredinin kanallarına eşit.
        var taksit = Tek(KasaHareketTurleri.KrediTaksidi, Kasim(7), 1_000m);
        Assert.Equal(new[] { 0m, 500m, 500m }, Tutarlar(taksit));
        Assert.All(new[] { alis, kira, kart, taksit }, s => Assert.Equal(0m, s.KanalDisi));
        // Tek kanallı satırlar da her kanal sütununu (sıfırlar dahil) taşır.
        Assert.Equal(new[] { 0m, 0m, 0m }, Tutarlar(Tek(KasaHareketTurleri.Gider, Kasim(5), 300m)));
        Assert.Equal(new[] { 2_500m, 0m, 0m }, Tutarlar(Tek(KasaHareketTurleri.Cek, Kasim(8), 2_500m)));
    }

    [Fact]
    public async Task Ortak_ve_sabit_gider_kanal_disi_sutununda()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await GecmisHaftayiKur(c);

        var hafta = await Hafta(c, Kasim(8));

        // Ortak gider haftada kanallara bölünmez; sabit gider kanal devrine girmez: ikisi de yalnız kanal dışı sütununda.
        var ortak = Assert.Single(hafta.Odenenler, s => s.Aciklama == "Ortak temizlik");
        Assert.Equal((KasaHareketTurleri.Gider, 300m, 300m), (ortak.Kaynak, ortak.KanalDisi, ortak.Toplam));
        Assert.Equal(new[] { 0m, 0m, 0m }, Tutarlar(ortak));
        var sabit = Assert.Single(hafta.Odenenler, s => s.Aciklama == "Elektrik");
        Assert.Equal((KasaHareketTurleri.SabitGider, 450m, 450m), (sabit.Kaynak, sabit.KanalDisi, sabit.Toplam));
        Assert.Equal(new[] { 0m, 0m, 0m }, Tutarlar(sabit));
        // Kanal dışı toplamı yalnız bu ikisidir: haftalık raporda ikisi de ToplamGiden'de, hiçbir kanalın Giden'inde değil.
        Assert.Equal(750m, hafta.Toplamlar.OdenenKanalDisi);
        Assert.All(hafta.Odenenler.Where(s => s != ortak && s != sabit), s => Assert.Equal(0m, s.KanalDisi));
        SutunlarRaporlaAyni(hafta, (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(2)));
    }

    [Fact]
    public async Task Iade_eksi_satiri_toplamlari_bozmaz()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await GecmisHaftayiKur(c);

        var hafta = await Hafta(c, Kasim(4));

        var iade = Assert.Single(hafta.Odenenler, s => s.Aciklama == "Deneme İade");
        Assert.Equal((Kasim(4), KasaHareketTurleri.Gider, -150m, 0m), (iade.Tarih, iade.Kaynak, iade.Toplam, iade.KanalDisi));
        Assert.Equal(new[] { 0m, -150m, 0m }, Tutarlar(iade));
        // Eksi satır aynı gün artı satırlardan sonra gelir (toplam büyükten küçüğe) ve sütun toplamı raporla yine aynıdır.
        Assert.Equal(new[] { 1_000m, -150m }, hafta.Odenenler.Where(s => s.Tarih == Kasim(4)).Select(s => s.Toplam));
        var rapor = (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(2));
        Assert.Equal(1_750m, hafta.Toplamlar.Odenen.Single(k => k.Kanal == Perakende).Tutar);
        SutunlarRaporlaAyni(hafta, rapor);
    }

    [Fact]
    public async Task Bu_haftanin_ozeti_bugune_kadar_ileri_tarihli_gider_odenenlerde_degil()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Gelir(c, Kasim(16), Mezat, 3_000m);
        await Gider(c, Kasim(16), "Pazartesi gideri", 400m, Mezat);
        await Gider(c, Bugun, "Bugünkü gider", 250m, Perakende);
        // Bugünden sonraya (aynı haftaya) elle girilmiş gider kasadan henüz çıkmadı.
        await Gider(c, Kasim(19), "İleri tarihli gider", 999m, Mezat);

        var hafta = await Hafta(c, Bugun);

        Assert.Equal((Kasim(16), Kasim(22), HaftaDurumlari.BuHafta), (hafta.Baslangic, hafta.Bitis, hafta.Durum));
        Assert.Equal(new[] { "Pazartesi gideri", "Bugünkü gider" }, hafta.Odenenler.Select(s => s.Aciklama));
        Assert.DoesNotContain(hafta.Odenenler, s => s.Tarih > Bugun);
        var ozet = hafta.Ozet!;
        Assert.Equal(new[] { 400m, 250m, 0m }, ozet.Kanallar.Select(k => k.Giden));
        Assert.Equal((3_000m, 650m, 2_350m), (ozet.ToplamGelen, ozet.ToplamGiden, ozet.KasaSonucu));
        // Özet bugüne kadardır: panelin (bugünle sınırlı) kasası ve kanal kasaları; haftalık rapor ileri tarihli gideri de sayar.
        var panel = (await c.GetFromJsonAsync<PanelDto>("/api/rapor/panel", Ct))!;
        Assert.Equal((panel.GuncelKasa, panel.BuHaftaSonucu), (ozet.KasaDevir, ozet.KasaSonucu));
        Assert.Equal(panel.Kanallar.Select(k => (k.Kanal, k.Bakiye)), ozet.Kanallar.Select(k => (k.Kanal, k.Devir)));
        var rapor = (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(16));
        Assert.Equal((1_399m, 1_649m), (rapor.Kanallar.Single(k => k.Kanal == Mezat).Giden, rapor.ToplamGiden));
        // Sütunların eşitliği bugüne kadarki özetle kurulur.
        Assert.Equal(new[] { 400m, 250m, 0m }, hafta.Toplamlar.Odenen.Select(k => k.Tutar));
        Assert.Equal(ozet.ToplamGiden, hafta.Odenenler.Sum(s => s.Toplam));
    }

    [Fact]
    public async Task Gelecek_haftada_ozet_yok_odenenler_bos()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await GecmisHaftayiKur(c);
        await Gider(c, Kasim(24), "Gelecek hafta gideri", 800m, Mezat);

        var hafta = await Hafta(c, Kasim(25));

        Assert.Equal((Kasim(23), Kasim(29), HaftaDurumlari.Gelecek), (hafta.Baslangic, hafta.Bitis, hafta.Durum));
        Assert.Equal(Kanallar, hafta.Kanallar);
        Assert.Null(hafta.Ozet);
        Assert.Empty(hafta.Odenenler);
        Assert.Null(hafta.Tahmin);
        Assert.Equal(Kanallar, hafta.Toplamlar.Odenen.Select(k => k.Kanal));
        Assert.All(hafta.Toplamlar.Odenen, k => Assert.Equal(0m, k.Tutar));
        Assert.Equal(0m, hafta.Toplamlar.OdenenKanalDisi);
        // Gelecek haftaya tarihli kayıtlı gider kasadan henüz çıkmadı: ödenecektir (HaftaOdeneceklerTests).
        var gider = Assert.Single(hafta.Odenecekler);
        Assert.Equal(("Gelecek hafta gideri", HaftaOdenecekTurleri.IleriTarihliGider, 800m), (gider.Aciklama, gider.Kaynak, gider.Toplam));
        Assert.Equal(new[] { 800m, 0m, 0m }, hafta.Toplamlar.Odenecek.Select(k => k.Tutar));
    }

    private static async Task<JsonElement> Hata(HttpClient c, DateOnly tarih)
    {
        var r = await c.GetAsync("/api/rapor/hafta?tarih=" + Gun(tarih), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).Clone();
    }

    private static string? TarihHatasi(JsonElement govde) => govde.GetProperty("errors").GetProperty("tarih")[0].GetString();

    [Fact]
    public async Task Sekiz_haftadan_ileri_400()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);

        // Sınır dahil: bugün + 56 gün (13 Ocak 2027) bakılabilir; ertesi gün 400.
        var son = await Hafta(c, Bugun.AddDays(56));
        Assert.Equal((new DateOnly(2027, 1, 11), new DateOnly(2027, 1, 17), HaftaDurumlari.Gelecek), (son.Baslangic, son.Bitis, son.Durum));
        Assert.Equal("En çok 8 hafta ileriye bakılabilir.", TarihHatasi(await Hata(c, Bugun.AddDays(57))));
        Assert.Equal("En çok 8 hafta ileriye bakılabilir.", TarihHatasi(await Hata(c, new DateOnly(2030, 1, 1))));
    }

    [Fact]
    public async Task Takip_baslangicindan_once_400()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);

        Assert.Equal("Tarih takip başlangıcından önce olamaz.", TarihHatasi(await Hata(c, Baslangic.AddDays(-1))));
        Assert.Equal("Tarih takip başlangıcından önce olamaz.", TarihHatasi(await Hata(c, new DateOnly(2026, 10, 5))));
        // Takip başlangıcı hafta ortasındaysa ilk dönem haftalık rapordaki gibi başlangıçta açılır.
        var ilk = await Hafta(c, Baslangic);
        var rapor = (await Haftalik(c))[0];
        Assert.Equal((Baslangic, new DateOnly(2026, 10, 11)), (rapor.Donem.Start, rapor.Donem.End));
        Assert.Equal((rapor.Donem.Start, rapor.Donem.End, HaftaDurumlari.Gecmis), (ilk.Baslangic, ilk.Bitis, ilk.Durum));
        OzetRaporlaAyni(ilk.Ozet, rapor);
    }

    [Fact]
    public async Task Ay_sonunda_kesilen_haftanin_donemi_dogru()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Gider(c, new(2026, 10, 30), "Ekim sonu gideri", 100m, Mezat);
        await Gider(c, Kasim(1), "Kasım başı gideri", 200m, Mezat);
        await Gider(c, Kasim(2), "Pazartesi gideri", 300m, Mezat);

        // 31 Ekim cumartesi: dönem 26–31 Ekim; 1 Kasım pazar tek günlük dönem; 2 Kasım yeni hafta.
        var ekim = await Hafta(c, new(2026, 10, 31));
        var kasimBasi = await Hafta(c, Kasim(1));
        var haftalik = await Haftalik(c);

        Assert.Equal((new DateOnly(2026, 10, 26), new DateOnly(2026, 10, 31)), (ekim.Baslangic, ekim.Bitis));
        Assert.Equal((Kasim(1), Kasim(1)), (kasimBasi.Baslangic, kasimBasi.Bitis));
        Assert.Equal(new[] { "Ekim sonu gideri" }, ekim.Odenenler.Select(s => s.Aciklama));
        Assert.Equal(new[] { "Kasım başı gideri" }, kasimBasi.Odenenler.Select(s => s.Aciklama));
        foreach (var hafta in new[] { ekim, kasimBasi })
        {
            var rapor = haftalik.Single(h => h.Donem.Start == hafta.Baslangic);
            Assert.Equal(rapor.Donem.End, hafta.Bitis);
            OzetRaporlaAyni(hafta.Ozet, rapor);
            SutunlarRaporlaAyni(hafta, rapor);
        }
        // Gelecekte de: 30 Kasım pazartesi tek günlük dönem, 1 Aralık yeni dönem.
        var kasimSonu = await Hafta(c, Kasim(30));
        var aralik = await Hafta(c, new(2026, 12, 1));
        Assert.Equal((Kasim(30), Kasim(30), HaftaDurumlari.Gelecek), (kasimSonu.Baslangic, kasimSonu.Bitis, kasimSonu.Durum));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 6)), (aralik.Baslangic, aralik.Bitis));
        // Bugünün dönemi de ayın içinde, pazartesiden pazara.
        var buHafta = await Hafta(c, Bugun);
        Assert.Equal((Kasim(16), Kasim(22)), (buHafta.Baslangic, buHafta.Bitis));
    }

    [Fact]
    public async Task Pasif_kanalin_payi_sutunda_gorunur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await AltinTohum.Post<JsonElement>(c, "/api/kanallar", new KanalYazDto("ESKI", false, 3));
        await GecmisHaftayiKur(c);
        await Gider(c, Kasim(3), "Pasif kanal gideri", 120m, "ESKI");
        await Gider(c, Kasim(10), "Sonraki hafta", 90m, Mezat);

        var hafta = await Hafta(c, Kasim(3));

        // Pasif kanalın o haftaki payı kendi sütununda görünür ve raporun Giden'iyle aynıdır.
        Assert.Equal(new[] { Mezat, Perakende, Toptan, "ESKI" }, hafta.Kanallar);
        var satir = Assert.Single(hafta.Odenenler, s => s.Aciklama == "Pasif kanal gideri");
        Assert.Equal(new[] { 0m, 0m, 0m, 120m }, Tutarlar(satir));
        var rapor = (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(2));
        Assert.Equal(120m, rapor.Kanallar.Single(k => k.Kanal == "ESKI").Giden);
        OzetRaporlaAyni(hafta.Ozet, rapor);
        SutunlarRaporlaAyni(hafta, rapor);
        // Pasif kanalın tutarı olmayan haftada sütunu yok; özet yine raporun bütün kanallarıdır.
        var sonraki = await Hafta(c, Kasim(10));
        Assert.Equal(Kanallar, sonraki.Kanallar);
        Assert.Contains(sonraki.Ozet!.Kanallar, k => k.Kanal == "ESKI");
        SutunlarRaporlaAyni(sonraki, (await Haftalik(c)).Single(h => h.Donem.Start == Kasim(9)));
        Assert.Equal(Kanallar, (await Hafta(c, Kasim(25))).Kanallar);
    }

    [Fact]
    public async Task Izleyici_okur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var editor = await Editor(f);
        await GecmisHaftayiKur(editor);
        (await editor.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-hafta-sifresi" }, Ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-hafta-sifresi" }, Ct)).EnsureSuccessStatusCode();

        var yol = "/api/rapor/hafta?tarih=" + Gun(Kasim(5));
        var izleyiciYaniti = await izleyici.GetAsync(yol, Ct);
        Assert.Equal(HttpStatusCode.OK, izleyiciYaniti.StatusCode);
        Assert.Equal(await (await editor.GetAsync(yol, Ct)).Content.ReadAsStringAsync(Ct), await izleyiciYaniti.Content.ReadAsStringAsync(Ct));
        // Kimliksiz istek haftalık raporla aynı yanıtı alır.
        using var kimliksiz = f.CreateClient();
        var haftalik = await kimliksiz.GetAsync("/api/rapor/haftalik", Ct);
        Assert.NotEqual(HttpStatusCode.OK, haftalik.StatusCode);
        Assert.Equal(haftalik.StatusCode, (await kimliksiz.GetAsync(yol, Ct)).StatusCode);
    }
}
