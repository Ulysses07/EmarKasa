using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Kasa.Api.Tests.AylikGiderTests;

namespace Kasa.Api.Tests;

/// <summary>
/// Kredi erken kapamasını geri alma (docs/specs/2026-12-05-kart-silme-geri-alma.md bölüm 4): erken kapama, iptal ettiği
/// taksitleri istek kaydında saklar; böylece önceden tek tek iptal edilmiş taksit geri alınırken yanlışlıkla canlanmaz. Geri alma
/// etkin kapamanın taksidini siler, kapamanın iptal ettiği ve hâlâ iptal edilmiş taksitleri geri getirir; tarihi geçmiş kapamada da
/// yapılır (sahibinin kararı A: kapama ödemesi kasadan kalkar, geri gelen taksitler kendi günlerinde kasaya işlenir), kapalı aya
/// dokunursa ay kilidiyle reddedilir. Bugün 25 Eylül 2026, takip başlangıcı 1 Haziran 2026.
/// </summary>
public class KrediErkenKapamaGeriAlmaTests
{
    private const string Yol = "/api/takip/krediler";

    /// <summary>Mevcut (çekimi kasaya girmeyen) kredi; ilk taksit verilen tarihte, sonrakiler aylık.</summary>
    private static Task<KrediTakipDto> Kredi(HttpClient c, DateOnly ilkTaksit, int sayi, decimal tutar) =>
        Post<KrediTakipDto>(c, Yol, new KrediTakipYaz(Guid.NewGuid(), "Banka kredisi", tutar * sayi, Today.AddMonths(-1), ilkTaksit, sayi, tutar, [1], MevcutKredi: true));

    private static Task<KrediTakipDto> Kapat(HttpClient c, KrediTakipDto kredi, DateOnly tarih, decimal tutar, Guid istekId) =>
        Post<KrediTakipDto>(c, $"{Yol}/{kredi.Id}/erken-kapat", new KrediKapatYaz(istekId, kredi.Surum, tarih, tutar, "Banka teklifi"));

    private const string KapamaYok = "Bu kredinin geri alınacak erken kapaması yok.";
    private const string ListeYok = "Bu kapamanın iptal ettiği taksitler bulunamadı; taksitleri tek tek düzeltin.";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(HttpStatusCode Durum, string Govde)> Onizle(HttpClient c, int id)
    {
        using var yanit = await c.GetAsync($"{Yol}/{id}/erken-kapama-geri-al", Ct);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(HttpStatusCode Durum, string Govde)> GeriAl(HttpClient c, KrediTakipDto kredi, string gerekce, Guid? istekId = null)
    {
        using var yanit = await c.PostAsJsonAsync($"{Yol}/{kredi.Id}/erken-kapama-geri-al", new KrediKapamaGeriAlYaz(istekId ?? Guid.NewGuid(), kredi.Surum, gerekce), Ct);
        return (yanit.StatusCode, await yanit.Content.ReadAsStringAsync(Ct));
    }

    private static T Basarili<T>((HttpStatusCode Durum, string Govde) yanit)
    {
        Assert.True(yanit.Durum == HttpStatusCode.OK, $"{yanit.Durum}: {yanit.Govde}");
        return JsonSerializer.Deserialize<T>(yanit.Govde, Web)!;
    }

    private static string Hata(string govde) => JsonDocument.Parse(govde).RootElement.GetProperty("hata").GetString()!;

    private static bool KapamaMi(KrediPlanTaksitDto t) => t.Not?.StartsWith("Erken kapama: ", StringComparison.Ordinal) == true;

    private static async Task<KrediTakipDto> Oku(HttpClient c, int id) => (await c.GetFromJsonAsync<KrediTakipDto>($"{Yol}/{id}", Ct))!;

    private static IEnumerable<(int Id, DateOnly Tarih, decimal Tutar, bool Iptal)> Plan(KrediTakipDto kredi) =>
        kredi.Taksitler.OrderBy(t => t.No).Select(t => (t.Id, t.Tarih, t.Tutar, t.Durum == "Iptal"));

    private static void SaatiAyarla(KasaWebFactory f, DateOnly gun) => ((SabitSaat)f.Saat!).Ayarla(gun);

    private static async Task<AyKilidiDto> AyiKapat(HttpClient c, DateOnly ay, bool ac = false)
    {
        var kilit = (await c.GetFromJsonAsync<AyKilidiDto>("/api/ay-kilidi", TestContext.Current.CancellationToken))!;
        return await Post<AyKilidiDto>(c, ac ? "/api/ay-kilidi/ac" : "/api/ay-kilidi/kapat", new AyKilidiYaz(Guid.NewGuid(), kilit.Surum, ay.Year, ay.Month, ac ? "Düzeltme" : "Ay tamamlandı"));
    }

    [Fact]
    public async Task Erken_kapama_iptal_ettigi_taksitleri_istek_kaydinda_saklar_once_iptal_edilmisi_saymaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        var altinci = kredi.Taksitler.Single(t => t.No == 6);
        var iptal = await c.PutAsJsonAsync($"{Yol}/{kredi.Id}/taksitler/{altinci.Id}",
            new KrediTaksitYaz(Guid.NewGuid(), kredi.Surum, altinci.Tarih, altinci.Tutar, altinci.Not, true, "Altıncı taksit kalktı"), TestContext.Current.CancellationToken);
        Assert.True(iptal.IsSuccessStatusCode, await iptal.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        kredi = (await iptal.Content.ReadFromJsonAsync<KrediTakipDto>(TestContext.Current.CancellationToken))!;
        var ucuncu = kredi.Taksitler.Single(t => t.No == 3);
        var istek = Guid.NewGuid();

        var kapali = await Kapat(c, kredi, ucuncu.Tarih, 500m, istek);

        var kapama = kapali.Taksitler.Single(t => t.Not == "Erken kapama: Banka teklifi");
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var kayit = db.FinansIstekler.Single(x => x.IstekId == istek);
        Assert.Equal("KrediKapat", kayit.Tur);
        Assert.Equal(kredi.Id, kayit.SonucId);
        var saklanan = JsonSerializer.Deserialize<KrediKapamaKaydi>(kayit.OncekiJson!)!;
        Assert.Equal(kapama.Id, saklanan.KapamaTaksitId);
        Assert.Equal(new[] { 3, 4, 5 }.Select(no => kredi.Taksitler.Single(t => t.No == no).Id).Order().ToList(), saklanan.IptalEdilenler);
    }
    [Fact]
    public async Task Erken_kapama_iptal_ettigi_taksitlerin_iptal_bayragini_koyar_ayni_istek_tekrari_istek_kaydini_degistirmez()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        var ucuncu = kredi.Taksitler.Single(t => t.No == 3);
        var istek = Guid.NewGuid();

        var kapali = await Kapat(c, kredi, ucuncu.Tarih, 500m, istek);

        // 3.–6. taksit kapamaya girdi: iptal bayrağı (Durum "Iptal") ve veritabanındaki Iptal alanı; 1. ve 2. etkin kalır.
        Assert.Equal(["Bekliyor", "Bekliyor", "Iptal", "Iptal", "Iptal", "Iptal"], kapali.Taksitler.Where(t => !KapamaMi(t)).OrderBy(t => t.No).Select(t => t.Durum));
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var kayit = db.FinansIstekler.AsNoTracking().Single(x => x.IstekId == istek);
        var iptalIds = JsonSerializer.Deserialize<KrediKapamaKaydi>(kayit.OncekiJson!)!.IptalEdilenler;
        Assert.All(iptalIds, id => Assert.True(db.TakipKrediTaksitler.AsNoTracking().Single(t => t.Id == id).Iptal));
        var oncekiJson = kayit.OncekiJson;

        // Aynı istek yeniden gönderilir (yanıt kaybı): taksit planı ve saklanan iptal listesi değişmez.
        var tekrar = await Kapat(c, kredi, ucuncu.Tarih, 500m, istek);

        Assert.Equal(Plan(kapali), Plan(tekrar));
        using var kapsam2 = f.Services.CreateScope();
        var db2 = kapsam2.ServiceProvider.GetRequiredService<KasaDbContext>();
        Assert.Equal(oncekiJson, db2.FinansIstekler.AsNoTracking().Single(x => x.IstekId == istek).OncekiJson);
        Assert.Equal(1, db2.FinansIstekler.Count(x => x.IstekId == istek));
    }

    [Fact]
    public async Task Olmayan_kredinin_erken_kapamasi_geri_alinamaz_404_iletisiyle()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);

        var onizleme = await Onizle(c, 9999);
        Assert.Equal(HttpStatusCode.NotFound, onizleme.Durum);
        var iletiOnizleme = Hata(onizleme.Govde);

        using var yanit = await c.PostAsJsonAsync($"{Yol}/9999/erken-kapama-geri-al", new KrediKapamaGeriAlYaz(Guid.NewGuid(), 1, "Yanlış kapama"), Ct);
        var govde = await yanit.Content.ReadAsStringAsync(Ct);
        Assert.True(yanit.StatusCode == HttpStatusCode.NotFound, $"{yanit.StatusCode}: {govde}");
        // Önizleme kredi adını söyler; geri alma isteği ortak değişiklik yolundan geçtiği için genel "Kayıt bulunamadı." der.
        Assert.Equal("Kredi bulunamadı.", iletiOnizleme);
        Assert.Equal("Kayıt bulunamadı.", Hata(govde));
    }

    /// <summary>30 Eylül'den başlayan 4 × 200 kredi 26 Eylül'de 700'e kapatılır; 5 Kasım'da kapama ödemesi kasadan düşmüştür. Geri
    /// alma kapama taksidini siler: eylül ve ekim taksitleri kendi günlerinde kasaya işlenir, kasım ve aralık taksitleri yeniden
    /// olaylarda ve haftanın ödeneceklerinde görünür.</summary>
    [Fact]
    public async Task Gecmis_tarihli_kapama_geri_alininca_kapama_odemesi_kalkar_taksitler_kendi_gunlerinde_kasaya_isler()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        var kasa0 = (await Panel(c)).GuncelKasa;
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());
        var kapama = kredi.Taksitler.Single(KapamaMi);
        SaatiAyarla(f, new DateOnly(2026, 11, 5));
        Assert.Equal(kasa0 - 700m, (await Panel(c)).GuncelKasa);

        var geri = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama"));

        Assert.DoesNotContain(geri.Taksitler, t => t.Id == kapama.Id);
        Assert.Equal(["KasayaIslendi", "KasayaIslendi", "Bekliyor", "Bekliyor"], geri.Taksitler.OrderBy(t => t.No).Select(t => t.Durum));
        Assert.Equal(kasa0 - 400m, (await Panel(c)).GuncelKasa);
        var ozet = (await c.GetFromJsonAsync<TakipOzetDto>("/api/takip/ozet?gun=60", Ct))!;
        Assert.Equal(geri.Taksitler.Where(t => t.No is 3 or 4).Select(t => t.Id).Order(),
            ozet.Olaylar.Where(o => o.Kaynak == "Kredi" && o.KaynakId == kredi.Id).Select(o => o.KalemId).Order());
        Assert.Contains((await HaftaAyrintisiTests.Hafta(c, new DateOnly(2026, 11, 30))).Odenecekler, k => k.Aciklama == "Banka kredisi / 3. taksit");
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var sil = db.DenetimOlaylari.Single(o => o.Varlik == "TakipKrediTaksit" && o.Tur == "Sil" && o.VarlikId == kapama.Id.ToString(CultureInfo.InvariantCulture));
        Assert.Equal("Yanlış kapama", sil.Gerekce);
    }

    /// <summary>İkinci kapama birincinin kapama taksidini de iptal eder: önce ikincisi geri alınır (birinci yeniden etkin olur), sonra
    /// birincisi; plan kapamasız ilk hâline döner.</summary>
    [Fact]
    public async Task Ust_uste_kapamada_once_ikincisi_sonra_birincisi_geri_alinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        kredi = await Kapat(c, kredi, Today.AddMonths(3), 500m, Guid.NewGuid());
        var a = kredi.Taksitler.Single(KapamaMi);
        kredi = await Kapat(c, kredi, Today.AddMonths(1), 900m, Guid.NewGuid());
        var b = kredi.Taksitler.Single(t => KapamaMi(t) && t.Durum != "Iptal");
        Assert.Equal("Iptal", kredi.Taksitler.Single(t => t.Id == a.Id).Durum);

        kredi = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "İkinci kapama yanlış"));

        Assert.DoesNotContain(kredi.Taksitler, t => t.Id == b.Id);
        Assert.Equal("Bekliyor", kredi.Taksitler.Single(t => t.Id == a.Id).Durum);
        Assert.Equal([1, 2, a.No], kredi.Taksitler.Where(t => t.Durum != "Iptal").Select(t => t.No).Order());

        kredi = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Birinci kapama da yanlış"));

        Assert.DoesNotContain(kredi.Taksitler, KapamaMi);
        Assert.Equal([1, 2, 3, 4, 5, 6], kredi.Taksitler.Where(t => t.Durum != "Iptal").Select(t => t.No).Order());
        Assert.Equal(1200m, kredi.KalanPlanliOdeme);
    }

    [Fact]
    public async Task Onizleme_kapama_taksitini_ve_geri_gelecek_sayiyi_verir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());
        var kapama = kredi.Taksitler.Single(KapamaMi);
        using var kapsam = f.Services.CreateScope();
        var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
        var olaySayisi = db.DenetimOlaylari.Count();

        var onizleme = Basarili<KrediKapamaGeriAlDto>(await Onizle(c, kredi.Id));

        Assert.Equal((kapama.Id, Today.AddDays(1), 700m, 4), (onizleme.KapamaTaksitId, onizleme.Tarih, onizleme.Tutar, onizleme.GeriGelenSayisi));
        var sonra = await Oku(c, kredi.Id);
        Assert.Equal(kredi.Surum, sonra.Surum);
        Assert.Equal(Plan(kredi), Plan(sonra));
        Assert.Equal(olaySayisi, db.DenetimOlaylari.Count());
    }

    [Fact]
    public async Task Etkin_kapama_yoksa_409()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);

        var onizleme = await Onizle(c, kredi.Id);
        Assert.Equal(HttpStatusCode.Conflict, onizleme.Durum);
        Assert.Equal(KapamaYok, Hata(onizleme.Govde));
        var geriAlma = await GeriAl(c, kredi, "Yanlış kapama");
        Assert.Equal(HttpStatusCode.Conflict, geriAlma.Durum);
        Assert.Equal(KapamaYok, Hata(geriAlma.Govde));

        // Geri alınmış kapama da etkin kapama değildir.
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());
        kredi = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama"));
        Assert.Equal(KapamaYok, Hata((await Onizle(c, kredi.Id)).Govde));
        geriAlma = await GeriAl(c, kredi, "Yine yanlış");
        Assert.Equal(HttpStatusCode.Conflict, geriAlma.Durum);
        Assert.Equal(KapamaYok, Hata(geriAlma.Govde));
        Assert.Equal(404, (int)(await Onizle(c, kredi.Id + 100)).Durum);
    }

    /// <summary>Sürüm öncesi kapamanın istek kaydında iptal listesi yoktur: liste denetim izinden, kapama taksidini ekleyen isteğin
    /// kimliğini taşıyan iptallerden okunur. Kapamadan önce elle iptal edilen taksit o isteğe ait değildir, geri gelmez.</summary>
    [Fact]
    public async Task Kapama_kaydi_olmayan_eski_kapama_denetim_izinden_geri_alinir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        var altinci = kredi.Taksitler.Single(t => t.No == 6);
        var iptal = await c.PutAsJsonAsync($"{Yol}/{kredi.Id}/taksitler/{altinci.Id}",
            new KrediTaksitYaz(Guid.NewGuid(), kredi.Surum, altinci.Tarih, altinci.Tutar, altinci.Not, true, "Altıncı taksit kalktı"), Ct);
        Assert.True(iptal.IsSuccessStatusCode, await iptal.Content.ReadAsStringAsync(Ct));
        var once = (await iptal.Content.ReadFromJsonAsync<KrediTakipDto>(Ct))!;
        var istek = Guid.NewGuid();
        kredi = await Kapat(c, once, once.Taksitler.Single(t => t.No == 3).Tarih, 500m, istek);
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            var kayit = db.FinansIstekler.Single(x => x.IstekId == istek);
            Assert.NotNull(kayit.OncekiJson);
            kayit.OncekiJson = null;
            db.SaveChanges();
        }

        Assert.Equal(3, Basarili<KrediKapamaGeriAlDto>(await Onizle(c, kredi.Id)).GeriGelenSayisi);
        var geri = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama"));

        Assert.Equal(Plan(once), Plan(geri));
        Assert.Equal(once.KalanPlanliOdeme, geri.KalanPlanliOdeme);
    }

    /// <summary>İptal listesi ne istek kaydında ne denetim izinde bulunan kapama (izsiz yazılmış eski veri) geri alınmaz; kullanıcı
    /// taksitleri tek tek düzeltir.</summary>
    [Fact]
    public async Task Iptal_listesi_bulunamayan_kapama_409_ile_tek_tek_duzeltilmesini_ister()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            var satirlar = db.TakipKrediTaksitler.Where(t => t.KrediId == kredi.Id).OrderBy(t => t.No).ToList();
            satirlar[4].Iptal = true;
            satirlar[5].Iptal = true;
            db.TakipKrediTaksitler.Add(new() { KrediId = kredi.Id, No = 7, Tarih = satirlar[4].Tarih, Tutar = 300m, Not = "Erken kapama: eski", DagilimJson = satirlar[4].DagilimJson });
            db.SaveChanges();
        }
        var once = await Oku(c, kredi.Id);

        var onizleme = await Onizle(c, kredi.Id);
        Assert.Equal(HttpStatusCode.Conflict, onizleme.Durum);
        Assert.Equal(ListeYok, Hata(onizleme.Govde));
        var geriAlma = await GeriAl(c, once, "Yanlış kapama");
        Assert.Equal(HttpStatusCode.Conflict, geriAlma.Durum);
        Assert.Equal(ListeYok, Hata(geriAlma.Govde));
        Assert.Equal(Plan(once), Plan(await Oku(c, kredi.Id)));
    }

    [Fact]
    public async Task Kapali_aya_dokunan_geri_alma_ay_kilidiyle_reddedilir()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        var kasa0 = (await Panel(c)).GuncelKasa;
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());
        SaatiAyarla(f, new DateOnly(2026, 11, 5));
        await AyiKapat(c, new DateOnly(2026, 9, 1));
        var once = await Oku(c, kredi.Id);

        var (durum, govde) = await GeriAl(c, once, "Yanlış kapama");

        Assert.Equal(HttpStatusCode.Conflict, durum);
        Assert.StartsWith("2026-09-30 tarihine kadar dönem kilitli.", Hata(govde));
        var sonra = await Oku(c, kredi.Id);
        Assert.Equal(once.Surum, sonra.Surum);
        Assert.Equal(Plan(once), Plan(sonra));
        Assert.Equal(kasa0 - 700m, (await Panel(c)).GuncelKasa);
    }

    [Fact]
    public async Task Ayni_istek_tekrari_ayni_sonucu_verir_farkli_icerik_409_eski_surum_409()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());
        var kapama = kredi.Taksitler.Single(KapamaMi);

        var eski = await GeriAl(c, kredi with { Surum = kredi.Surum + 5 }, "Yanlış kapama");
        Assert.Equal(HttpStatusCode.Conflict, eski.Durum);
        Assert.Equal("Kayıt değişmiş. Yenileyip tekrar deneyin.", Hata(eski.Govde));

        var istek = Guid.NewGuid();
        var ilk = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama", istek));
        var ikinci = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama", istek));
        Assert.Equal(ilk.Surum, ikinci.Surum);
        Assert.Equal(Plan(ilk), Plan(ikinci));
        using (var kapsam = f.Services.CreateScope())
        {
            var db = kapsam.ServiceProvider.GetRequiredService<KasaDbContext>();
            Assert.Single(db.DenetimOlaylari.Where(o => o.Varlik == "TakipKrediTaksit" && o.Tur == "Sil" && o.VarlikId == kapama.Id.ToString(CultureInfo.InvariantCulture)));
        }

        var farkli = await GeriAl(c, kredi, "Başka açıklama", istek);
        Assert.Equal(HttpStatusCode.Conflict, farkli.Durum);
        Assert.Equal("ISTEK_KIMLIGI_CAKISMASI", JsonDocument.Parse(farkli.Govde).RootElement.GetProperty("kod").GetString());
        Assert.Equal(ilk.Surum, (await Oku(c, kredi.Id)).Surum);
    }

    /// <summary>Kapamanın iptal ettiği bir ileri taksit sonradan elle geri açılırsa geri alma onu ikinci kez saymaz ve ona dokunmaz.</summary>
    [Fact]
    public async Task Elle_geri_acilan_taksit_ikinci_kez_sayilmaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddMonths(1), 6, 200m);
        var ilkEtkin = kredi.Taksitler.Count(t => t.Durum != "Iptal");
        kredi = await Kapat(c, kredi, kredi.Taksitler.Single(t => t.No == 3).Tarih, 500m, Guid.NewGuid());
        var dorduncu = kredi.Taksitler.Single(t => t.No == 4);
        var ac = await c.PutAsJsonAsync($"{Yol}/{kredi.Id}/taksitler/{dorduncu.Id}",
            new KrediTaksitYaz(Guid.NewGuid(), kredi.Surum, dorduncu.Tarih, dorduncu.Tutar, dorduncu.Not, false, "Dördüncü taksit sürüyor"), Ct);
        Assert.True(ac.IsSuccessStatusCode, await ac.Content.ReadAsStringAsync(Ct));
        kredi = (await ac.Content.ReadFromJsonAsync<KrediTakipDto>(Ct))!;

        Assert.Equal(kredi.Taksitler.Count(t => t.Durum == "Iptal"), Basarili<KrediKapamaGeriAlDto>(await Onizle(c, kredi.Id)).GeriGelenSayisi);
        Assert.Equal(3, kredi.Taksitler.Count(t => t.Durum == "Iptal"));
        var geri = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama"));

        Assert.Equal(ilkEtkin, geri.Taksitler.Count(t => t.Durum != "Iptal"));
        Assert.Equal([1, 2, 3, 4, 5, 6], geri.Taksitler.Select(t => t.No).Order());
    }

    /// <summary>Geri alınan kapamanın isteği yeniden gelirse (ör. istemcinin yeniden denemesi) kayıtlı yanıt döner; kredi yeniden
    /// kapatılmaz.</summary>
    [Fact]
    public async Task Geri_alinan_kapamanin_eski_istegi_krediyi_yeniden_kapatmaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        var kasa0 = (await Panel(c)).GuncelKasa;
        var kapatma = new KrediKapatYaz(Guid.NewGuid(), kredi.Surum, Today.AddDays(1), 700m, "Banka teklifi");
        kredi = await Post<KrediTakipDto>(c, $"{Yol}/{kredi.Id}/erken-kapat", kapatma);
        var geri = Basarili<KrediTakipDto>(await GeriAl(c, kredi, "Yanlış kapama"));
        var kasa = (await Panel(c)).GuncelKasa;

        var tekrar = await c.PostAsJsonAsync($"{Yol}/{kredi.Id}/erken-kapat", kapatma, Ct);

        Assert.Equal(HttpStatusCode.OK, tekrar.StatusCode);
        var sonra = await Oku(c, kredi.Id);
        Assert.DoesNotContain(sonra.Taksitler, KapamaMi);
        Assert.Equal(geri.Surum, sonra.Surum);
        Assert.Equal(Plan(geri), Plan(sonra));
        Assert.Equal(kasa, (await Panel(c)).GuncelKasa);
        SaatiAyarla(f, new DateOnly(2026, 11, 5));
        Assert.Equal(kasa0 - 400m, (await Panel(c)).GuncelKasa);
    }

    [Fact]
    public async Task Gerekcesiz_geri_alma_400()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());

        foreach (var gerekce in new[] { "", "   ", new string('a', 2001) })
        {
            var (durum, govde) = await GeriAl(c, kredi, gerekce);
            Assert.Equal(HttpStatusCode.BadRequest, durum);
            Assert.Equal("Açıklama/ad boş olamaz ve 2000 karakteri aşamaz.", Hata(govde));
        }
        Assert.Equal(Plan(kredi), Plan(await Oku(c, kredi.Id)));
    }

    [Fact]
    public async Task Izleyici_geri_alamaz()
    {
        await using var f = Fabrika();
        using var c = await Editor(f);
        var kredi = await Kredi(c, Today.AddDays(5), 4, 200m);
        kredi = await Kapat(c, kredi, Today.AddDays(1), 700m, Guid.NewGuid());
        (await c.PutAsJsonAsync("/api/ayarlar/izleyici-sifre", new { yeniSifre = "izleyici-kapama-sifresi" }, Ct)).EnsureSuccessStatusCode();
        using var izleyici = f.CreateClient();
        (await izleyici.PostAsJsonAsync("/api/auth/login", new { kullanici = "", sifre = "izleyici-kapama-sifresi" }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await Onizle(izleyici, kredi.Id)).Durum);
        Assert.Equal(HttpStatusCode.Forbidden, (await GeriAl(izleyici, kredi, "Yanlış kapama")).Durum);
        Assert.Equal(Plan(kredi), Plan(await Oku(c, kredi.Id)));
    }
}
