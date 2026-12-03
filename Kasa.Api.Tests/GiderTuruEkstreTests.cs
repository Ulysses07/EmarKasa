using Kasa.Core;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kasa.Api.Data;
using Kasa.Api.YapayZeka;
using Kasa.Core.Kodlar;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kasa.Api.Tests;

/// <summary>Ekstrede gider türü (docs/specs/2026-12-02-gider-turleri.md "Tür nereden gelir" ve "Bankanın satır kalıpları"): açıklama kalıbından
/// varsayılan, satır kaydında tür, kural, hafıza ve yapay zekâ önerisi. Satırlar spec'teki kalıplarla, uydurma üye işyeri numarası ve tutarla kurulur.</summary>
public class GiderTuruEkstreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DateOnly Bugun => KasaWebFactory.VarsayilanBugun;
    private static DateOnly G(int once) => Bugun.AddDays(-once);
    private static object?[] S(params object?[] h) => h;

    // Uydurma üye işyeri numaraları: <A> web POS, <B> mağaza POS.
    private const string WebBrut = "Kart İşlemleri - İşyeri:700100200 (Satış) N019 Yurt İçi Kredi Kartı WebPOS İşlemi";
    private const string WebPesin = "Kart İşlemleri - İşyeri:700100200 (Satış) N019 Yurt İçi Kredi Kartı WebPOS Üye İşyeri Ücreti - Peşin";
    private const string WebTaksit = "Kart İşlemleri - İşyeri:700100200 (Satış) O086 QNB Kredi Kartı WebPOS Üye İşyeri Ücreti - Taksit";
    private const string WebVpos = "Kart İşlemleri - İşyeri:700100200 (Satış) E008 Enpara K. K. VPOS Tek Tak. Satış Üye İşyeri Ücreti - Taksit";
    private const string MagazaBsmv = "Kart İşlemleri - İşyeri:700100300 (Satış) O033 QNB Kredi Kartı İşlemi BSMV";
    private const string MagazaTaksitBsmv = "Kart İşlemleri - İşyeri:700100300 (Satış) E024 Enpara D. K. POS Tek Taks. Satış Taksitli İşlem BSMV";
    private const string KrediKomisyon = "Diğer - 4401 numaralı Hesap Nakdi Kredi kullandırımına ait Komisyon Ücreti";
    private const string KrediBsmv = "Diğer - 4401 numaralı Hesap Nakdi Kredi kullandırımına ait BSMV Ücreti";
    private const string EftUcreti = "Transfer İşlemleri - 5566 EFT Ücreti";
    private const string BsmvTahsilati = "Transfer İşlemleri - BSMV Tahsilatı";
    private const string KartOdemesi = "Kart İşlemleri - Cep Şube 1234 nolu kart ödemesi";

    // ---- Açıklama kalıbı (madde 6) ----

    [Theory]
    [InlineData(WebPesin)]
    [InlineData(WebTaksit)]
    [InlineData(WebVpos)]
    [InlineData(MagazaBsmv)]
    [InlineData(MagazaTaksitBsmv)]
    public void Aciklamadan_kart_ucreti_ve_bsmv_pos_komisyonu(string aciklama) =>
        Assert.Equal(GiderTurleri.PosKomisyonu, GiderTuruOnerisi.Aciklamadan(aciklama, -34.50m));

    [Theory]
    [InlineData(KrediKomisyon)]
    [InlineData(KrediBsmv)]
    [InlineData("Diğer - 4401 numaralı Hesap Nakdi Kredi kullandırımına ait Masraf")]
    [InlineData("Kredi İşlemleri - Kredili Mevduat Hesabı Faiz Tahsilatı")]
    [InlineData("Kredi İşlemleri - Kredili Mevduat Hesabı KKDF Tahsilatı")]
    public void Aciklamadan_nakdi_kredi_komisyon_ve_bsmv_kredi_masrafi(string aciklama) =>
        Assert.Equal(GiderTurleri.KrediMasrafi, GiderTuruOnerisi.Aciklamadan(aciklama, -120m));

    [Theory]
    [InlineData(EftUcreti)]
    [InlineData(BsmvTahsilati)]
    [InlineData("Transfer İşlemleri - 5566 Havale Ücreti")]
    [InlineData("Hesap İşlemleri - Hesap İşletim Komisyonu")]
    public void Aciklamadan_eft_ucreti_ve_bsmv_tahsilati_banka_masrafi(string aciklama) =>
        Assert.Equal(GiderTurleri.BankaMasrafi, GiderTuruOnerisi.Aciklamadan(aciklama, -8.25m));

    [Theory]
    [InlineData("Ödeme İşlemleri - 4A Prim Borcu SGK Ödemesi")]
    [InlineData("Ödeme İşlemleri - 4B Bağkur Cari Dönem Prim Tahsilatı SGK Ödemesi")]
    [InlineData("Ödeme İşlemleri - Bağ-Kur Prim Ödemesi")]
    [InlineData("Ödeme İşlemleri - GİB Gelir Vergisi Ödemesi")]
    public void Aciklamadan_sgk_ve_bagkur_vergi_sgk(string aciklama) =>
        Assert.Equal(GiderTurleri.VergiSgk, GiderTuruOnerisi.Aciklamadan(aciklama, -4_200m));

    [Theory]
    [InlineData("Mevduat İşlemleri - Kasım Maaş Ödemesi")]
    [InlineData("Mevduat İşlemleri - Kasım Huzur Hakkı Ödemesi")]
    public void Aciklamadan_maas_ve_huzur_hakki_maas(string aciklama) =>
        Assert.Equal(GiderTurleri.Maas, GiderTuruOnerisi.Aciklamadan(aciklama, -25_000m));

    [Fact]
    public void Aciklamadan_kart_odemesi_ve_giris_bos()
    {
        // Kart ödemesi gider değildir; bugünkü gibi kart ödemesi olarak işlenir.
        Assert.Null(GiderTuruOnerisi.Aciklamadan(KartOdemesi, -5_000m));
        // Giriş (brüt kart satışı, iade edilen ücret) gider türü almaz.
        Assert.Null(GiderTuruOnerisi.Aciklamadan(WebBrut, 1_000m));
        Assert.Null(GiderTuruOnerisi.Aciklamadan(WebPesin, 34.50m));
        Assert.Null(GiderTuruOnerisi.Aciklamadan("Mevduat İşlemleri - Kasım Maaş Ödemesi", 25_000m));
        // Kalıba uymayan çıkış türsüz kalır (uydurulmaz).
        Assert.Null(GiderTuruOnerisi.Aciklamadan("FAST ALFA BETA TICARET", -900m));
        // Yönü bilinmeyen tutar açıklamaya göre değerlendirilir.
        Assert.Equal(GiderTurleri.BankaMasrafi, GiderTuruOnerisi.Aciklamadan(EftUcreti, null));
    }

    /// <summary>"-sız/-suz" ile biten sözcük olumsuzdur (ücretsiz, komisyonsuz, faizsiz, masrafsız) ve kalıba sayılmaz; taksit ya da anapara geçen
    /// faiz satırı kredinin tamamıdır, faiz varsayılanı almaz.</summary>
    [Theory]
    [InlineData("Transfer İşlemleri - Ücretsiz FAST Gönderimi")]
    [InlineData("Transfer İşlemleri - Ücretsiz EFT")]
    [InlineData("Hesap İşlemleri - Komisyonsuz Havale")]
    [InlineData("Kredi İşlemleri - Faizsiz Kredi Kullandırımı")]
    [InlineData("Diğer - 4401 numaralı Hesap Nakdi Kredi kullandırımına ait Masrafsız İşlem")]
    [InlineData("Kredi İşlemleri - Taksit Tahsilatı Anapara+Faiz")]
    [InlineData("Kredi İşlemleri - 4401 Kredi Taksit Tahsilatı Faiz")]
    [InlineData("Kredi İşlemleri - Anapara ve Faiz Ödemesi")]
    public void Aciklamadan_olumsuz_sozcuk_ve_taksit_faizi_tursuz(string aciklama) =>
        Assert.Null(GiderTuruOnerisi.Aciklamadan(aciklama, -1_500m));

    [Theory]
    [InlineData(MagazaBsmv, GiderTurleri.PosKomisyonu)]
    [InlineData(MagazaTaksitBsmv, GiderTurleri.PosKomisyonu)]
    [InlineData(KrediBsmv, GiderTurleri.KrediMasrafi)]
    [InlineData(BsmvTahsilati, GiderTurleri.BankaMasrafi)]
    [InlineData("Diğer - BSMV Vergi Tahsilatı", GiderTurleri.BankaMasrafi)]
    [InlineData("Diğer - Banka ve Sigorta Muameleleri Vergisi", GiderTurleri.BankaMasrafi)]
    public void Bsmv_hicbir_zaman_vergi_sgk_olmaz(string aciklama, string beklenen)
    {
        var tur = GiderTuruOnerisi.Aciklamadan(aciklama, -12.40m);
        Assert.NotEqual(GiderTurleri.VergiSgk, tur);
        Assert.Equal(beklenen, tur);
    }

    // ---- Öneri ----

    [Fact]
    public async Task Kuralsiz_ekstrede_komisyon_satirlari_pos_komisyonu_onerisiyle_gelir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var once = await c.GetStringAsync("/api/rapor/panel", Ct);
        var d = await Banka(c, S(G(3), WebBrut, 10_000), S(G(3), WebPesin, -250), S(G(3), MagazaBsmv, -12.50m), S(G(3), KrediKomisyon, -300), S(G(3), EftUcreti, -8));
        var o = await Oneriler(c, d.Id);
        Assert.Equal(new string?[] { null, GiderTurleri.PosKomisyonu, GiderTurleri.PosKomisyonu, GiderTurleri.KrediMasrafi, GiderTurleri.BankaMasrafi }, o.Select(x => x.GiderTuru));
        Assert.Equal(new string?[] { null, GiderTuruKaynaklari.Aciklama, GiderTuruKaynaklari.Aciklama, GiderTuruKaynaklari.Aciklama, GiderTuruKaynaklari.Aciklama },
            o.Select(x => x.GiderTuruKaynagi));
        Assert.All(o, x => Assert.Equal("Yok", x.Durum));
        // Öneri mali kayıt üretmez.
        Assert.Equal(once, await c.GetStringAsync("/api/rapor/panel", Ct));
    }

    // ---- Satır kaydı ----

    [Fact]
    public async Task Kayitli_gider_satiri_turu_isleme_ve_ekstre_kaydina_yazar()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Banka(c, S(G(3), "YURTICI KARGO 4455", -150), S(G(3), WebPesin, -250));
        await Kaydet(c, d.Id, d.Surum, [Satir(d, 1, giderTuru: GiderTurleri.KargoNakliye), Satir(d, 2, giderTuru: "")]);
        var kayitlar = Kayitlar(f, d.Id);
        // Açık seçim kaydedilir; boş dize açıklama kalıbının varsayılanını da boşaltır.
        Assert.Equal((GiderTurleri.KargoNakliye, GiderTurleri.KargoNakliye, (decimal?)150m), kayitlar[1]);
        Assert.Equal(((string?)null, (string?)null, (decimal?)250m), kayitlar[2]);
    }

    [Fact]
    public async Task Eski_istemci_ekstre_satiri_turu_aciklamadan_alir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Banka(c, S(G(3), EftUcreti, -8), S(G(3), WebPesin, -250), S(G(3), "YURTICI KARGO 4455", -150), S(G(3), WebBrut, 1_000));
        // 2.7.0 istemcisinin gövdesi: satırda giderTuru alanı yok.
        object Eski(int no, string tur)
        {
            var s = d.Satirlar.Single(s => s.No == no);
            return new { satirNo = no, tarih = s.Tarih, aciklama = s.Aciklama, tutar = s.Tutar, islemTuru = tur, dagilimTuru = DagilimBicimleri.Genel, dagilimlar = Array.Empty<object>() };
        }
        await Kaydet(c, d.Id, d.Surum, [Eski(1, EkstreIslemTurleri.Gider), Eski(2, EkstreIslemTurleri.Gider), Eski(3, EkstreIslemTurleri.Gider), Eski(4, EkstreIslemTurleri.Gelir)]);
        var kayitlar = Kayitlar(f, d.Id);
        Assert.Equal((GiderTurleri.BankaMasrafi, GiderTurleri.BankaMasrafi), (kayitlar[1].Kayit, kayitlar[1].Islem));
        Assert.Equal((GiderTurleri.PosKomisyonu, GiderTurleri.PosKomisyonu), (kayitlar[2].Kayit, kayitlar[2].Islem));
        Assert.Equal(((string?)null, (string?)null), (kayitlar[3].Kayit, kayitlar[3].Islem));
        Assert.Null(kayitlar[4].Kayit);
    }

    /// <summary>Okunan satırın tutarı mutlaktır, yönü ayrıdır: eski istemcinin gider diye kaydettiği giriş satırı (ücret iadesi) açıklama
    /// kalıbından tür almaz.</summary>
    [Fact]
    public async Task Eski_istemci_giris_satirini_gider_kaydederse_tur_almaz()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Banka(c, S(G(3), "Transfer İşlemleri - 5566 EFT Ücreti İadesi", 8), S(G(3), EftUcreti, -8));
        Assert.Equal(new[] { "Giris", "Cikis" }, d.Satirlar.Select(s => s.Yon));
        object Eski(int no)
        {
            var s = d.Satirlar.Single(s => s.No == no);
            return new { satirNo = no, tarih = s.Tarih, aciklama = s.Aciklama, tutar = s.Tutar, islemTuru = EkstreIslemTurleri.Gider, dagilimTuru = DagilimBicimleri.Genel, dagilimlar = Array.Empty<object>() };
        }
        await Kaydet(c, d.Id, d.Surum, [Eski(1), Eski(2)]);
        var kayitlar = Kayitlar(f, d.Id);
        Assert.Equal(((string?)null, (string?)null, (decimal?)8m), kayitlar[1]);
        Assert.Equal((GiderTurleri.BankaMasrafi, GiderTurleri.BankaMasrafi, (decimal?)8m), kayitlar[2]);
    }

    [Fact]
    public async Task Gider_olmayan_satirda_tur_reddedilir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Banka(c, S(G(3), WebBrut, 1_000));
        var (kod, hata) = await Hata(c, $"/api/ekstre-aktar/{d.Id}/onizleme",
            new EkstreKaydetYaz(Guid.NewGuid(), d.Surum, [Satir(d, 1, EkstreIslemTurleri.Gelir, GiderTurleri.PosKomisyonu)]));
        Assert.Equal((HttpStatusCode.BadRequest, "Satır 1: Gider türü yalnız gider satırında seçilir."), (kod, hata));
        Assert.Empty(Kayitlar(f, d.Id));
    }

    [Theory]
    [InlineData("Yakit")]
    [InlineData(GiderTurleri.KartOdemesi)]
    public async Task Ekstre_satirinda_listede_olmayan_tur_reddedilir(string tur)
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var d = await Banka(c, S(G(3), EftUcreti, -8));
        var (kod, hata) = await Hata(c, $"/api/ekstre-aktar/{d.Id}/onizleme", new EkstreKaydetYaz(Guid.NewGuid(), d.Surum, [Satir(d, 1, giderTuru: tur)]));
        Assert.Equal((HttpStatusCode.BadRequest, "Satır 1: Gider türü listede yok."), (kod, hata));
    }

    /// <summary>Tekrar özeti türü yalnız doluyken katar: türsüz satırın özeti alan eklenmeden önceki biçimle (aynı alanlar, aynı sıra) aynıdır.</summary>
    [Fact]
    public void Tursuz_satirin_ozeti_alan_eklenmeden_onceki_bicimle_ayni()
    {
        var satir = new EkstreSatirYaz(3, G(3), EftUcreti, 8m, EkstreIslemTurleri.Gider, DagilimBicimleri.Genel, [], KrediKartiId: null, KaynakHarcamaId: null);
        var eski = new[] { new { satir.SatirNo, satir.Tarih, satir.Aciklama, satir.Tutar, satir.IslemTuru, satir.DagilimTuru, satir.Dagilimlar, satir.KrediKartiId, satir.KaynakHarcamaId, satir.EslesenKayitTuru, satir.EslesenKayitId } };
        Assert.Equal(JsonSerializer.Serialize(eski), JsonSerializer.Serialize(EkstreAktarmaEndpoints.SatirOzetleri([satir])));
        Assert.Contains("\"GiderTuru\":\"BankaMasrafi\"", JsonSerializer.Serialize(EkstreAktarmaEndpoints.SatirOzetleri([satir with { GiderTuru = GiderTurleri.BankaMasrafi }])));
        Assert.Contains("\"GiderTuru\":\"\"", JsonSerializer.Serialize(EkstreAktarmaEndpoints.SatirOzetleri([satir with { GiderTuru = "" }])));
    }

    // ---- Kural ----

    private static object Kural(string kosul, string? giderTuru, string tur = EkstreIslemTurleri.Gider, string? yon = "Cikis", int surum = 0, string ad = "Kural", bool turAlaniVar = true)
    {
        var govde = new Dictionary<string, object?>
        {
            ["istekId"] = Guid.NewGuid(),
            ["surum"] = surum,
            ["ad"] = ad,
            ["kaynak"] = EkstreKaynaklari.Banka,
            ["banka"] = null,
            ["aciklamaIcerir"] = kosul,
            ["yon"] = yon,
            ["islemTuru"] = tur,
            ["dagilimTuru"] = DagilimBicimleri.Genel,
            ["kanalIds"] = Array.Empty<int>(),
            ["aktif"] = true,
        };
        if (turAlaniVar)
            govde["giderTuru"] = giderTuru;
        return govde;
    }

    [Fact]
    public async Task Kural_turu_oneride_once_gelir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var kural = await Post<EkstreKuralDto>(c, "/api/ekstre-aktar/kurallar", Kural("EFT ÜCRETİ", GiderTurleri.Diger));
        Assert.Equal(GiderTurleri.Diger, kural.GiderTuru);
        // Türsüz kural türü belirlemez: sıradaki adım (burada açıklama kalıbı) önerir.
        await Post<EkstreKuralDto>(c, "/api/ekstre-aktar/kurallar", Kural("ÜYE İŞYERİ ÜCRETİ", null));
        Assert.Equal(new string?[] { GiderTurleri.Diger, null }, (await c.GetFromJsonAsync<List<EkstreKuralDto>>("/api/ekstre-aktar/kurallar", Ct))!.Select(k => k.GiderTuru));
        var d = await Banka(c, S(G(3), EftUcreti, -8), S(G(3), WebPesin, -250), S(G(3), WebBrut, 1_000));
        var o = await Oneriler(c, d.Id);
        Assert.Equal(("Oneri", EkstreIslemTurleri.Gider, GiderTurleri.Diger, GiderTuruKaynaklari.Kural), (o[0].Durum, o[0].IslemTuru, o[0].GiderTuru, o[0].GiderTuruKaynagi));
        Assert.Equal(("Oneri", GiderTurleri.PosKomisyonu, GiderTuruKaynaklari.Aciklama), (o[1].Durum, o[1].GiderTuru, o[1].GiderTuruKaynagi));
        Assert.Equal(((string?)null, (string?)null), (o[2].GiderTuru, o[2].GiderTuruKaynagi));
    }

    [Fact]
    public async Task Ayni_satira_farkli_tur_oneren_kurallar_celisir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        await Post<EkstreKuralDto>(c, "/api/ekstre-aktar/kurallar", Kural("EFT ÜCRETİ", GiderTurleri.Diger));
        await Post<EkstreKuralDto>(c, "/api/ekstre-aktar/kurallar", Kural("TRANSFER İŞLEMLERİ", GiderTurleri.BankaMasrafi));
        var d = await Banka(c, S(G(3), EftUcreti, -8));
        Assert.Equal("Celiski", (await Oneriler(c, d.Id)).Single().Durum);
    }

    [Theory]
    [InlineData(EkstreIslemTurleri.Gelir, "Giris", GiderTurleri.PosKomisyonu, "Gider türü yalnız gider kuralında seçilir.")]
    [InlineData(EkstreIslemTurleri.Atla, null, GiderTurleri.BankaMasrafi, "Gider türü yalnız gider kuralında seçilir.")]
    [InlineData(EkstreIslemTurleri.Gider, "Cikis", "Yakit", "Gider türü listede yok.")]
    [InlineData(EkstreIslemTurleri.Gider, "Cikis", GiderTurleri.KrediTaksidi, "Gider türü listede yok.")]
    public async Task Gider_olmayan_kuralda_tur_reddedilir(string islemTuru, string? yon, string giderTuru, string ileti)
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        Assert.Equal((HttpStatusCode.BadRequest, ileti), await Hata(c, "/api/ekstre-aktar/kurallar", Kural("KOMISYON", giderTuru, islemTuru, yon)));
        Assert.Empty((await c.GetFromJsonAsync<List<EkstreKuralDto>>("/api/ekstre-aktar/kurallar", Ct))!);
    }

    [Fact]
    public async Task Eski_istemci_kural_duzenlemesi_turu_korur()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var k = await Post<EkstreKuralDto>(c, "/api/ekstre-aktar/kurallar", Kural("EFT ÜCRETİ", GiderTurleri.BankaMasrafi));
        // 2.7.0 gövdesi: giderTuru alanı yok → kayıtlı tür korunur.
        k = await Put(c, k.Id, Kural("EFT ÜCRETİ", null, surum: k.Surum, ad: "EFT masrafı", turAlaniVar: false));
        Assert.Equal(("EFT masrafı", GiderTurleri.BankaMasrafi), (k.Ad, k.GiderTuru));
        // Boş dize türü bilerek boşaltır.
        k = await Put(c, k.Id, Kural("EFT ÜCRETİ", "", surum: k.Surum));
        Assert.Null(k.GiderTuru);
        // Gider olmaktan çıkan kural türünü taşımaz (eski istemci alanı göndermese de).
        k = await Put(c, k.Id, Kural("EFT ÜCRETİ", GiderTurleri.BankaMasrafi, surum: k.Surum));
        k = await Put(c, k.Id, Kural("EFT ÜCRETİ", null, EkstreIslemTurleri.Atla, null, k.Surum, turAlaniVar: false));
        Assert.Null(k.GiderTuru);
    }

    // ---- Hafıza ----

    [Fact]
    public async Task Hafiza_son_kararin_turunu_onerir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        var ilk = await Banka(c, S(G(20), "YURTICI KARGO REF 1122", -150));
        await Kaydet(c, ilk.Id, ilk.Surum, [Satir(ilk, 1, giderTuru: GiderTurleri.KargoNakliye)]);
        var d = await Banka(c, S(G(3), "YURTICI KARGO REF 3344", -200));
        var o = (await Oneriler(c, d.Id)).Single();
        Assert.Equal((EkstreHafizaDurumlari.Hazir, GiderTurleri.KargoNakliye, GiderTuruKaynaklari.Hafiza, GiderTurleri.KargoNakliye),
            (o.Durum, o.GiderTuru, o.GiderTuruKaynagi, o.Hafiza!.GiderTuru));
        // Kayıtlı işlemin türünü değiştirmek hafızaya öğretir.
        int islemId, surum;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KasaDbContext>();
            var kayit = db.EkstreKayitlar.Single(k => k.BelgeId == ilk.Id);
            islemId = kayit.IslemId!.Value;
            surum = db.Islemler.Single(i => i.Id == islemId).Surum;
        }
        (await c.PutAsJsonAsync($"/api/islemler/{islemId}/gider-turu", new { giderTuru = GiderTurleri.Diger, surum }, Ct)).EnsureSuccessStatusCode();
        o = (await Oneriler(c, d.Id)).Single();
        Assert.Equal((GiderTurleri.Diger, GiderTuruKaynaklari.Hafiza), (o.GiderTuru, o.GiderTuruKaynagi));
    }

    /// <summary>Tür kararların uyuşma imzasına girmez: yalnız türü farklı iki karar uyuşur, hafıza son kararın türünü hazır önerir, liste çelişki
    /// saymaz, yapay zekâ örneği son türle kalır.</summary>
    [Fact]
    public async Task Hafiza_yalniz_turu_farkli_kararlarda_son_turu_hazir_onerir()
    {
        await using var f = new YapayZekaliFabrika { Saat = new SabitSaat(Bugun) };
        using var c = await Editor(f);
        var ilk = await Banka(c, S(G(30), "YURTICI KARGO REF 1122", -150));
        await Kaydet(c, ilk.Id, ilk.Surum, [Satir(ilk, 1, giderTuru: GiderTurleri.KargoNakliye)]);
        var ikinci = await Banka(c, S(G(20), "YURTICI KARGO REF 2233", -180));
        await Kaydet(c, ikinci.Id, ikinci.Surum, [Satir(ikinci, 1, giderTuru: GiderTurleri.Diger)]);
        var d = await Banka(c, S(G(3), "YURTICI KARGO REF 3344", -200), S(G(3), "ELEKTRIK FATURA 881", -900));
        var o = (await Oneriler(c, d.Id))[0];
        Assert.Equal((EkstreHafizaDurumlari.Hazir, EkstreIslemTurleri.Gider, GiderTurleri.Diger, GiderTuruKaynaklari.Hafiza, GiderTurleri.Diger, 2),
            (o.Durum, o.IslemTuru, o.GiderTuru, o.GiderTuruKaynagi, o.Hafiza!.GiderTuru, o.Hafiza.Adet));
        var hafiza = Assert.Single((await c.GetFromJsonAsync<List<EkstreHafizaDto>>("/api/ekstre-aktar/hafiza", Ct))!);
        Assert.Equal(("YURTICI KARGO REF", 2, false), (hafiza.Anahtar, hafiza.Adet, hafiza.Celiskili));
        f.Istemci.Yanitlari(Y(2, GiderTurleri.Fatura));
        await Post<YapayZekaSonucDto>(c, $"/api/ekstre-aktar/{d.Id}/yapay-zeka", new YapayZekaSorYaz(Guid.NewGuid()));
        Assert.Contains($"CIKIS | YURTICI KARGO REF => Gider, Genel, {GiderTurleri.Diger}", Assert.Single(f.Istemci.Istekler).Baglam);
    }

    /// <summary>Tür alanından önceki (türsüz) kararlar ve sonra verilen türlü karar uyuşur: yayından sonra bir kerelik "Kontrol" olmaz.</summary>
    [Fact]
    public async Task Hafiza_tursuz_eski_kararlar_ve_yeni_turlu_karar_hazir_kalir()
    {
        await using var f = KasaWebFactory.Sabit(Bugun);
        using var c = await Editor(f);
        foreach (var (once, tur) in new[] { (40, ""), (30, ""), (20, GiderTurleri.KargoNakliye) })
        {
            var b = await Banka(c, S(G(once), $"YURTICI KARGO REF {1000 + once}", -150));
            await Kaydet(c, b.Id, b.Surum, [Satir(b, 1, giderTuru: tur)]);
        }
        var d = await Banka(c, S(G(3), "YURTICI KARGO REF 3344", -200));
        var o = (await Oneriler(c, d.Id)).Single();
        Assert.Equal((EkstreHafizaDurumlari.Hazir, GiderTurleri.KargoNakliye, GiderTuruKaynaklari.Hafiza, 3),
            (o.Durum, o.GiderTuru, o.GiderTuruKaynagi, o.Hafiza!.Adet));
        Assert.False(Assert.Single((await c.GetFromJsonAsync<List<EkstreHafizaDto>>("/api/ekstre-aktar/hafiza", Ct))!).Celiskili);
    }

    // ---- Yapay zekâ ----

    private sealed class SahteIstemci : IYapayZekaIstemcisi
    {
        public List<YapayZekaIstegi> Istekler { get; } = [];
        public Func<YapayZekaIstegi, Task<YapayZekaYaniti>> Yanitla { get; set; } = _ => Task.FromResult(Yanit());
        public Task<YapayZekaYaniti> SorAsync(YapayZekaIstegi istek, CancellationToken ct) { Istekler.Add(istek); return Yanitla(istek); }
        public void Yanitlari(params object[] satirlar) => Yanitla = _ => Task.FromResult(Yanit(satirlar));
    }
    private static YapayZekaYaniti Yanit(params object[] satirlar) => new(JsonSerializer.Serialize(new { satirlar }), null, 1_000, 400, 2_000, 500);
    private static object Y(int no, string kategori) => new { no, tur = EkstreIslemTurleri.Gider, dagilim = DagilimBicimleri.Genel, kanallar = Array.Empty<int>(), guven = YapayZekaGuvenleri.Yuksek, kategori, aciklama = "" };

    private sealed class YapayZekaliFabrika : KasaWebFactory
    {
        public SahteIstemci Istemci { get; } = new();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["YapayZeka:Etkin"] = "true", ["YapayZeka:Anahtar"] = "test-anahtari" }));
            builder.ConfigureServices(s => { s.RemoveAll<IYapayZekaIstemcisi>(); s.AddSingleton<IYapayZekaIstemcisi>(Istemci); });
        }
    }

    [Fact]
    public async Task Yapay_zeka_listede_olmayan_kategoriyi_bos_sayar()
    {
        await using var f = new YapayZekaliFabrika { Saat = new SabitSaat(Bugun) };
        using var c = await Editor(f);
        var d = await Banka(c, S(G(3), "EFT UCRETI 5566", -8), S(G(3), "YURTICI KARGO 552", -300), S(G(3), "ELEKTRIK FATURA 881", -900));
        f.Istemci.Yanitlari(Y(1, "kargo"), Y(2, GiderTurleri.KargoNakliye), Y(3, GiderTurleri.KartOdemesi));
        await Post<YapayZekaSonucDto>(c, $"/api/ekstre-aktar/{d.Id}/yapay-zeka", new YapayZekaSorYaz(Guid.NewGuid()));

        // Yanıt şemasında kategori yalnız seçilebilir tür kodları ve boş olabilir; yönerge kodları ve görünen adları söyler.
        var istek = Assert.Single(f.Istemci.Istekler);
        var kategori = JsonNode.Parse(istek.Sema)!["properties"]!["satirlar"]!["items"]!["properties"]!["kategori"]!;
        Assert.Equal(GiderTuruListesi.Secilebilir.Append(""), kategori["enum"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.All(GiderTuruListesi.Secilebilir, k => Assert.Contains($"{k} = {GiderTuruListesi.Ad(k)}", istek.Yonerge));

        var o = await Oneriler(c, d.Id);
        Assert.All(o, x => Assert.Equal(YapayZekaDurumlari.Oneri, x.Durum));
        // Listede olmayan kategori boştur; tür sıradaki adımdan (açıklama kalıbı) gelir.
        Assert.Equal(("", GiderTurleri.BankaMasrafi, GiderTuruKaynaklari.Aciklama, "Yapay zekâ (yüksek güven)."),
            (o[0].YapayZeka!.Kategori, o[0].GiderTuru, o[0].GiderTuruKaynagi, o[0].Aciklama));
        // Listedeki kod öneridir; metin görünen adı yazar.
        Assert.Equal((GiderTurleri.KargoNakliye, GiderTurleri.KargoNakliye, GiderTuruKaynaklari.YapayZeka, "Yapay zekâ (yüksek güven): Kargo ve nakliye."),
            (o[1].YapayZeka!.Kategori, o[1].GiderTuru, o[1].GiderTuruKaynagi, o[1].Aciklama));
        // Kaynaktan gelen tür kullanıcıya seçtirilmez: yapay zekâ da öneremez.
        Assert.Equal(("", (string?)null), (o[2].YapayZeka!.Kategori, o[2].GiderTuru));
    }

    // ---- Yardımcılar ----

    private static async Task<HttpClient> Editor(KasaWebFactory f)
    {
        var c = await f.EditorClientAsync();
        (await c.PutAsJsonAsync("/api/ayarlar", new { takipBaslangic = new DateOnly(Bugun.Year, 1, 1), kasaAcilisDevri = 1000m }, Ct)).EnsureSuccessStatusCode();
        return c;
    }

    private static async Task<EkstreBelgeDto> Banka(HttpClient c, params object?[][] satirlar)
    {
        var dosya = TestExcel.Xlsx(("H", [S("Tarih", "Açıklama", "Tutar (TL)"), .. satirlar]));
        using var form = new MultipartFormDataContent
        { { new StringContent("Banka"), "kaynak" }, { new StringContent("Akbank"), "banka" }, { new StringContent("Ana hesap"), "hesapAdi" }, { new ByteArrayContent(dosya), "dosya", "banka.xlsx" } };
        var r = await c.PostAsync("/api/ekstre-aktar/yukle", form, Ct);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<EkstreBelgeDto>(Ct))!;
    }

    private static EkstreSatirYaz Satir(EkstreBelgeDto d, int no, string tur = EkstreIslemTurleri.Gider, string? giderTuru = null)
    {
        var s = d.Satirlar.Single(s => s.No == no);
        return new(no, s.Tarih!.Value, s.Aciklama, s.Tutar!.Value, tur, DagilimBicimleri.Genel, [], GiderTuru: giderTuru);
    }

    private static async Task Kaydet(HttpClient c, int id, int surum, object[] satirlar)
    {
        var onizleme = await Post<EkstreOnizlemeDto>(c, $"/api/ekstre-aktar/{id}/onizleme", new { istekId = Guid.NewGuid(), surum, satirlar });
        await Post<EkstreBelgeDto>(c, $"/api/ekstre-aktar/{id}/kaydet", new { istekId = Guid.NewGuid(), surum, satirlar, onizlemeOzeti = onizleme.OnizlemeOzeti, tekrarOnay = true });
    }

    /// <summary>Belgenin iptal edilmemiş kayıtları satır numarasıyla: ekstre kaydının ve işlemin türü, işlemin tutarı.</summary>
    private static Dictionary<int, (string? Kayit, string? Islem, decimal? Tutar)> Kayitlar(KasaWebFactory f, int belgeId)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KasaDbContext>();
        return db.EkstreKayitlar.Where(k => k.BelgeId == belgeId && !k.Iptal).ToList().ToDictionary(k => k.SatirNo, k =>
        {
            var islem = k.IslemId is { } id ? db.Islemler.Single(i => i.Id == id) : null;
            return (k.GiderTuru, islem?.GiderTuru, islem?.TutarTl);
        });
    }

    private static async Task<List<EkstreKuralOnerisi>> Oneriler(HttpClient c, int id) =>
        (await c.GetFromJsonAsync<List<EkstreKuralOnerisi>>($"/api/ekstre-aktar/{id}/oneriler", Ct))!;

    private static async Task<T> Post<T>(HttpClient c, string yol, object govde)
    {
        var r = await c.PostAsJsonAsync(yol, govde, Ct);
        Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode}: {await r.Content.ReadAsStringAsync(Ct)}");
        return (await r.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private static async Task<EkstreKuralDto> Put(HttpClient c, int id, object govde)
    {
        var r = await c.PutAsJsonAsync($"/api/ekstre-aktar/kurallar/{id}", govde, Ct);
        Assert.True(r.IsSuccessStatusCode, $"{r.StatusCode}: {await r.Content.ReadAsStringAsync(Ct)}");
        return (await r.Content.ReadFromJsonAsync<EkstreKuralDto>(Ct))!;
    }

    private static async Task<(HttpStatusCode Kod, string Hata)> Hata(HttpClient c, string yol, object govde)
    {
        var r = await c.PostAsJsonAsync(yol, govde, Ct);
        return (r.StatusCode, (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hata").GetString()!);
    }
}
