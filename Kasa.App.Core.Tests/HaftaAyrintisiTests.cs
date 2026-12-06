using System.Net;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core.Tests;

/// <summary>Haftanın ayrıntısı görünüm modeli (docs/specs/2026-12-03-haftanin-ayrintisi.md "Masaüstü / iOS"): satırlar kanal sırasıyla, durumlara göre
/// bölümler, ileri sınır, kendi hata iletisi ve Haftalık listesinden seçim. Testlerin "bugün"ü 3 Aralık 2026 perşembe (en çok 56 gün: 28 Ocak 2027);
/// kanal adları, kişiler ve tutarlar uydurmadır.</summary>
public class HaftaAyrintisiTests
{
    private static readonly DateOnly Bugun = new(2026, 12, 3);
    private static readonly string[] Kanallar = ["MEZAT", "PERAKENDE"];

    private static HaftaAyrintisiViewModel Vm(SahteApi api) => new(api, auth: TestOturumu.Ac(), zaman: new IslemEditorTests.SabitZaman(Bugun));

    private static IReadOnlyList<HaftaKanalTutari> Tutarlar(decimal mezat, decimal perakende) => [new("MEZAT", mezat), new("PERAKENDE", perakende)];

    private static HaftaKalemiDto Kalem(DateOnly tarih, string aciklama, string kaynak, decimal mezat, decimal perakende, decimal kanalDisi = 0m,
        string? tur = null, bool otomatik = false, bool gecikmis = false, string? not = null)
        => new(tarih, aciklama, kaynak, tur, otomatik, gecikmis, not, Tutarlar(mezat, perakende), kanalDisi, mezat + perakende + kanalDisi);

    private static HaftaAyrintisiDto Hafta(DateOnly bas, DateOnly bit, string durum, IReadOnlyList<HaftaKalemiDto>? odenenler = null,
        IReadOnlyList<HaftaKalemiDto>? odenecekler = null, HaftaOzetiDto? ozet = null, HaftaTahminiDto? tahmin = null, string? uyari = null)
        => new(bas, bit, durum, Kanallar, ozet, odenenler ?? [], odenecekler ?? [],
            new HaftaToplamlariDto(Tutarlar(0m, 0m), 0m, Tutarlar(0m, 0m), 0m), tahmin, uyari);

    private static readonly DateOnly Aralik1 = new(2026, 12, 1), Aralik6 = new(2026, 12, 6);

    [Fact]
    public async Task Ayrinti_yuklenir_satirlar_kanal_sirasiyla()
    {
        // Sunucu kanal tutarlarını yanıtın sırasıyla yazar; satır yine de ayrıntının kanal sırasında görünür.
        var tersSirali = new HaftaKalemiDto(new DateOnly(2026, 12, 2), "Deneme Nakliyat", KasaHareketTurleri.Gider, GiderTurleri.KargoNakliye, false, false, null,
            [new("PERAKENDE", 40m), new("MEZAT", 1_250m)], 10m, 1_300m);
        var kartOdemesi = Kalem(new DateOnly(2026, 12, 3), "Deneme kartı", KasaHareketTurleri.KartOdemesi, 1_200m, 800m);
        var ekstre = Kalem(new DateOnly(2026, 12, 5), "Deneme kartı", HaftaOdenecekTurleri.KartEkstresi, 700m, 300m);
        var ozet = new HaftaOzetiDto([new("MEZAT", 5_000m, 2_450m, 2_550m, 100m), new("PERAKENDE", 0m, 840m, -840m, 20m)], 5_000m, 3_290m, 1_710m, 120m);
        var toplamlar = new HaftaToplamlariDto([new("PERAKENDE", 840m), new("MEZAT", 2_450m)], 10m, Tutarlar(700m, 300m), 0m);
        var api = new SahteApi
        {
            HaftaAyrintisi = new HaftaAyrintisiDto(Aralik1, Aralik6, HaftaDurumlari.BuHafta, Kanallar, ozet, [tersSirali, kartOdemesi], [ekstre], toplamlar, null),
        };
        var vm = Vm(api);

        await vm.YukleAsync(new DateOnly(2026, 12, 3));

        Assert.Equal([new DateOnly(2026, 12, 3)], api.HaftaAyrintisiIstekleri);
        Assert.Null(vm.Hata);
        Assert.Equal("1–6 Aralık 2026", vm.Baslik);
        Assert.Equal(HaftaDurumlari.BuHafta, vm.Durum);
        Assert.Equal(Kanallar, vm.KanalAdlari);
        var kargo = vm.Odenenler[0];
        Assert.Equal(("02 Ara", "Deneme Nakliyat", "Kargo ve nakliye"), (kargo.TarihMetni, kargo.Aciklama, kargo.TurAdi));
        Assert.Equal(new[] { 1_250m, 40m }, kargo.KanalTutarlari);
        Assert.Equal((10m, 1_300m), (kargo.KanalDisi, kargo.Toplam));
        Assert.Equal("Gider", kargo.KaynakAdi);
        // Aynı kod ödenende "Kart ödemesi", ödenecekte "Kart ekstresi" okunur.
        Assert.Equal("Kart ödemesi", vm.Odenenler[1].KaynakAdi);
        Assert.Equal("Kart ekstresi", vm.Odenecekler[0].KaynakAdi);
        Assert.Null(vm.Odenenler[1].TurAdi);
        Assert.Equal(new[] { 2_450m, 840m }, vm.OdenenToplami!.KanalTutarlari);
        Assert.Equal(3_300m, vm.OdenenToplami.Toplam);
        Assert.Equal(1_000m, vm.OdenecekToplami!.Toplam);
        Assert.Equal(["MEZAT", "PERAKENDE", "Toplam"], vm.OzetSatirlari.Select(s => s.Ad));
        Assert.Equal((5_000m, 2_450m, 2_550m, 100m), (vm.OzetSatirlari[0].Gelen, vm.OzetSatirlari[0].Giden, vm.OzetSatirlari[0].Sonuc, vm.OzetSatirlari[0].Devir));
        Assert.Equal((5_000m, 3_290m, 1_710m, 120m), (vm.OzetSatirlari[2].Gelen, vm.OzetSatirlari[2].Giden, vm.OzetSatirlari[2].Sonuc, vm.OzetSatirlari[2].Devir));
    }

    [Fact]
    public async Task Tahminde_yalniz_kanal_disi_satiri_odenecek_tutardir()
    {
        // Kanal ve Genel kasa satırları bakiyedir (artı yeşil); Kanal dışı ödenecek toplamıdır, gelir gibi yeşil görünmemeli.
        var api = new SahteApi { HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, tahmin: new HaftaTahminiDto(Tutarlar(900m, -120m), 300m, 1_080m)) };
        var vm = Vm(api);

        await vm.YukleAsync(Bugun);

        Assert.Equal([false, false, true, false], vm.TahminSatirlari.Select(t => t.Odenecek));
        Assert.Equal("Kanal dışı", vm.TahminSatirlari.Single(t => t.Odenecek).Ad);
    }

    [Theory]
    [InlineData("2026-11-30", "2026-11-30", "30 Kasım 2026")]
    [InlineData("2026-12-01", "2026-12-06", "1–6 Aralık 2026")]
    [InlineData("2026-12-31", "2026-12-31", "31 Aralık 2026")]
    [InlineData("2026-12-28", "2027-01-03", "28 Aralık – 3 Ocak 2027")]
    public void Hafta_basligi_tek_gunluk_donemde_tek_tarih_yazar(string bas, string bit, string beklenen)
        => Assert.Equal(beklenen, HaftaAyrintisiViewModel.HaftaBasligi(DateOnly.Parse(bas), DateOnly.Parse(bit)));

    [Fact]
    public async Task Gecmis_haftada_tahmin_yok_bu_haftada_var()
    {
        var gecmis = Hafta(new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29), HaftaDurumlari.Gecmis,
            ozet: new HaftaOzetiDto([], 0m, 0m, 0m, 0m));
        var buHafta = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta,
            tahmin: new HaftaTahminiDto(Tutarlar(900m, -120m), 300m, 1_080m));
        var api = new SahteApi();
        var vm = Vm(api);

        api.HaftaAyrintisi = gecmis;
        await vm.YukleAsync(new DateOnly(2026, 11, 25));
        Assert.Empty(vm.TahminSatirlari);
        Assert.False(vm.OdenecekBolumuVar);
        Assert.Null(vm.BuguneKadarNotu);
        Assert.Equal("23–29 Kasım 2026", vm.Baslik);

        api.HaftaAyrintisi = buHafta;
        await vm.YukleAsync(Bugun);
        Assert.True(vm.OdenecekBolumuVar);
        Assert.Equal("Bugüne kadar girilmiş gelir ve giderle.", vm.BuguneKadarNotu);
        Assert.Equal(["MEZAT", "PERAKENDE", "Kanal dışı", "Genel kasa"], vm.TahminSatirlari.Select(t => t.Ad));
        Assert.Equal(new[] { 900m, -120m, 300m, 1_080m }, vm.TahminSatirlari.Select(t => t.Tutar));
        Assert.Equal("Bugüne kadar girilmiş gelir ve giderle.", vm.TahminNotu);

        // Gelecek haftada özet yok; ödenecekler bölümü görünür.
        api.HaftaAyrintisi = Hafta(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 13), HaftaDurumlari.Gelecek);
        await vm.YukleAsync(new DateOnly(2026, 12, 8));
        Assert.Empty(vm.OzetSatirlari);
        Assert.Empty(vm.TahminSatirlari);
        Assert.True(vm.OdenecekBolumuVar);
        Assert.Null(vm.BuguneKadarNotu);
    }

    [Fact]
    public async Task Sonraki_hafta_sekiz_haftayi_asmaz()
    {
        // Bugünden 56 gün sonrası 28 Ocak 2027 perşembe: haftası 25–31 Ocak son hafta.
        var api = new SahteApi { HaftaAyrintisiGetir = (t, _) => Task.FromResult(Hafta(t, t.AddDays(6), HaftaDurumlari.Gelecek)) };
        var vm = Vm(api);

        await vm.YukleAsync(new DateOnly(2027, 1, 18));
        Assert.True(vm.SonrakiHaftaVar);
        await vm.SonrakiHaftaCommand.ExecuteAsync(null);
        Assert.Equal(new DateOnly(2027, 1, 25), api.HaftaAyrintisiIstekleri[^1]);

        Assert.False(vm.SonrakiHaftaVar);
        Assert.False(vm.SonrakiHaftaCommand.CanExecute(null));
        var istek = api.HaftaAyrintisiIstekleri.Count;
        vm.SonrakiHaftaCommand.Execute(null);
        Assert.Equal(istek, api.HaftaAyrintisiIstekleri.Count);

        // Önceki hafta ayrıntının ilk gününden bir gün öncesidir.
        await vm.OncekiHaftaCommand.ExecuteAsync(null);
        Assert.Equal(new DateOnly(2027, 1, 24), api.HaftaAyrintisiIstekleri[^1]);
    }

    [Fact]
    public async Task Hata_kendi_metninde_haftalik_bozulmaz()
    {
        const string Ileti = "Tarih takip başlangıcından önce olamaz.";
        var api = new SahteApi
        {
            HaftalikListe = [new HaftalikOzetDto(new DonemDto(Aralik1, Aralik6, 2026, 12), [], 0m, 0m, 100m, 100m)],
            HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, odenenler: [Kalem(Aralik1, "Deneme gider", KasaHareketTurleri.Gider, 50m, 0m)]),
        };
        var haftalik = new HaftalikViewModel(api);
        var vm = Vm(api);
        await haftalik.YukleAsync();
        await vm.YukleAsync(Bugun);

        api.HaftaAyrintisiGetir = (_, _) => Task.FromException<HaftaAyrintisiDto>(new KasaApiException(HttpStatusCode.BadRequest, Ileti));
        await vm.OncekiHaftaCommand.ExecuteAsync(null);

        Assert.Equal(Ileti, vm.Hata);
        Assert.Null(haftalik.Hata);
        Assert.Single(haftalik.Donemler);
        // Önceki haftanın verisi silinmez (soluk), gezinme gösterilen haftadan sürer.
        Assert.Equal("1–6 Aralık 2026", vm.Baslik);
        Assert.Single(vm.Odenenler);
        Assert.True(vm.VeriEski);
        Assert.Equal(new DateOnly(2026, 11, 30), api.HaftaAyrintisiIstekleri[^1]);

        api.HaftaAyrintisiGetir = null;
        await vm.SonrakiHaftaCommand.ExecuteAsync(null);
        Assert.Null(vm.Hata);
        Assert.Equal(new DateOnly(2026, 12, 7), api.HaftaAyrintisiIstekleri[^1]);
    }

    [Fact]
    public async Task Gecikmis_ve_not_satirda_gorunur()
    {
        var gecikmis = Kalem(new DateOnly(2026, 12, 1), "Deneme Tedarik", HaftaOdenecekTurleri.Cek, 2_500m, 0m, gecikmis: true);
        var ekstre = Kalem(Aralik6, "Deneme kartı", HaftaOdenecekTurleri.KartEkstresi, 0m, 0m, 500m, not: "Ekstre henüz kesilmedi.");
        var taksit = Kalem(new DateOnly(2026, 12, 5), "Deneme kredisi", HaftaOdenecekTurleri.KrediTaksidi, 500m, 500m, otomatik: true);
        var normal = Kalem(new DateOnly(2026, 12, 4), "Depo kirası", HaftaOdenecekTurleri.AylikGider, 1_000m, 0m);
        var api = new SahteApi { HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, odenecekler: [gecikmis, ekstre, taksit, normal]) };
        var vm = Vm(api);

        await vm.YukleAsync(Bugun);

        var (g, e, t, n) = (vm.Odenecekler[0], vm.Odenecekler[1], vm.Odenecekler[2], vm.Odenecekler[3]);
        Assert.Equal((true, false, null, "Çek"), (g.Gecikmis, g.Otomatik, g.Not, g.KaynakAdi));
        Assert.Equal((false, "Ekstre henüz kesilmedi.", 500m, 500m), (e.Gecikmis, e.Not, e.KanalDisi, e.Toplam));
        Assert.Equal((true, "Kredi taksidi"), (t.Otomatik, t.KaynakAdi));
        Assert.Equal((false, false, null, "Aylık gider"), (n.Gecikmis, n.Otomatik, n.Not, n.KaynakAdi));
        Assert.Equal("01 Ara", g.TarihMetni);
    }

    [Fact]
    public async Task Bos_bolum_metinleri()
    {
        var api = new SahteApi { HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta) };
        var vm = Vm(api);
        await vm.YukleAsync(Bugun);
        Assert.Equal("Bu hafta ödeme yok.", vm.OdenenBos);
        Assert.Equal("Bu haftaya vadesi düşen ödeme yok.", vm.OdenecekBos);

        api.HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, [Kalem(Aralik1, "Deneme gider", KasaHareketTurleri.Gider, 5m, 0m)],
            [Kalem(Aralik6, "Deneme çek", HaftaOdenecekTurleri.Cek, 5m, 0m)]);
        await vm.YukleAsync(Bugun);
        Assert.Null(vm.OdenenBos);
        Assert.Null(vm.OdenecekBos);
    }

    [Fact]
    public async Task Sunucu_uyarisi_odenecek_listesinin_ustunde_gosterilir()
    {
        const string Uyari = "Ödenecekler eksik olabilir: bir çek kaydı okunamadı.";
        var api = new SahteApi { HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, uyari: Uyari) };
        var vm = Vm(api);
        await vm.YukleAsync(Bugun);
        Assert.Equal(Uyari, vm.Uyari);

        api.HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, uyari: " ");
        await vm.YukleAsync(Bugun);
        Assert.Null(vm.Uyari);
    }

    [Fact]
    public async Task Oturum_degisince_ayrinti_temizlenir_ve_yenileme_ayni_haftayi_ister()
    {
        var auth = TestOturumu.Ac();
        var api = new SahteApi { HaftaAyrintisi = Hafta(Aralik1, Aralik6, HaftaDurumlari.BuHafta, odenenler: [Kalem(Aralik1, "Deneme gider", KasaHareketTurleri.Gider, 5m, 0m)]) };
        var vm = new HaftaAyrintisiViewModel(api, auth: auth, zaman: new IslemEditorTests.SabitZaman(Bugun));
        await vm.YukleAsync(new DateOnly(2026, 12, 2));
        await vm.YukleAsync();
        Assert.Equal([new DateOnly(2026, 12, 2), Aralik1], api.HaftaAyrintisiIstekleri);

        TestOturumu.YeniOturum(auth, Rol.Izleyici);

        Assert.Null(vm.Veri);
        Assert.Empty(vm.Odenenler);
        Assert.Equal("", vm.Baslik);
        Assert.False(vm.OncekiHaftaCommand.CanExecute(null));
    }

    [Fact]
    public void Haftalik_hafta_secilince_tarih_belirlenir_ve_gelecek_sekiz_hafta_listelenir()
    {
        var vm = new HaftalikViewModel(new SahteApi(), zaman: new IslemEditorTests.SabitZaman(Bugun));
        var satir = new HaftalikSatir(new HaftalikOzetDto(new DonemDto(Aralik1, Aralik6, 2026, 12), [], 0m, 0m, 0m, 0m));

        vm.HaftaSecCommand.Execute(satir);

        Assert.Equal(Aralik1, vm.SeciliHaftaTarihi);
        var liste = vm.GelecekHaftalar;
        Assert.Equal(8, liste.Count);
        Assert.Equal(new DateOnly(2026, 12, 7), liste[0]);
        Assert.Equal(new DateOnly(2027, 1, 25), liste[^1]);
        Assert.All(liste, t => Assert.Equal(DayOfWeek.Monday, t.DayOfWeek));
        Assert.All(liste, t => Assert.True(t <= Bugun.AddDays(56)));

        vm.GelecekHaftaSecCommand.Execute(liste[2]);
        Assert.Equal(new DateOnly(2026, 12, 21), vm.SeciliHaftaTarihi);
    }
}
