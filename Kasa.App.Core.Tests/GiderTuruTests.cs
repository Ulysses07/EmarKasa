using System.Net;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;
using GiderTuruListesi = Kasa.Core.GiderTuruListesi;

namespace Kasa.App.Core.Tests;

/// <summary>Gider türü (docs/specs/2026-12-02-gider-turleri.md "Masaüstü / iOS"): seçenekler, işlem formu, liste süzgeci, türünü değiştir,
/// ekstre satırı ve aylık tür dağılımı. Tür yalnız sınıflandırmadır; hiçbir tutar değişmez.</summary>
public class GiderTuruTests
{
    private static readonly DateOnly Gun = new(2026, 3, 5);
    private static IslemDto Islem(int id, string? tur = null, int surum = 3) => new(id, Gun, "Kargo", 75m, "MEZAT", GiderTipi.Cari, null, Surum: surum, GiderTuru: tur);
    private static GiderTuruSecenegi Secenek(string kod) => GiderTuruSecimi.Secenekler.Single(s => s.Kod == kod);

    private static IslemlerViewModel Form(SahteApi api, Rol rol = Rol.Editor) => new(api, TestOturumu.Ac(rol))
    { DuzenTarih = new DateTime(2026, 3, 5), DuzenCari = "Kargo", DuzenTutar = 75m, DuzenKanal = "MEZAT", DuzenTip = GiderTipi.Cari };

    [Fact]
    public void Secenekler_belirlenmemis_ile_baslar_ve_11_tur_icerir()
    {
        var s = GiderTuruSecimi.Secenekler;
        Assert.Equal(12, s.Count);
        Assert.Equal(new GiderTuruSecenegi("", "Türü belirlenmemiş"), s[0]);
        Assert.Equal(GiderTuruListesi.Secilebilir, s.Skip(1).Select(x => x.Kod));
        Assert.Equal(GiderTuruListesi.Secilebilir.Select(GiderTuruListesi.Ad), s.Skip(1).Select(x => x.Ad));
    }

    [Fact]
    public async Task Islem_formu_turu_acikca_gonderir_bos_secim_bos_dize()
    {
        var api = new SahteApi();
        var vm = Form(api);
        Assert.Equal("", vm.SeciliGiderTuru.Kod);

        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Equal("", api.SonIslemOlustur!.GiderTuru);

        vm.DuzenTarih = new DateTime(2026, 3, 5);
        vm.DuzenCari = "Pos";
        vm.DuzenTutar = 12m;
        vm.DuzenKanal = "MEZAT";
        vm.SeciliGiderTuru = Secenek(GiderTurleri.PosKomisyonu);
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Equal(GiderTurleri.PosKomisyonu, api.SonIslemOlustur!.GiderTuru);
        // Kayıttan sonra form boş yeni kayda döner: tür de "belirlenmemiş"e.
        Assert.Equal("", vm.SeciliGiderTuru.Kod);
    }

    [Fact]
    public async Task Duzenleme_kayitli_turu_secili_getirir()
    {
        var api = new SahteApi();
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        vm.Duzenle(Islem(5, GiderTurleri.Maas));

        Assert.Equal(GiderTurleri.Maas, vm.SeciliGiderTuru.Kod);
        Assert.False(vm.GiderTuruSaltOkunur);
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Equal(GiderTurleri.Maas, api.SonIslemGuncelle!.Value.G.GiderTuru);

        // Türü olmayan kaydın düzenlemesi de türü açıkça (boş dize) gönderir.
        vm.Duzenle(Islem(6));
        Assert.Equal("", vm.SeciliGiderTuru.Kod);
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Equal("", api.SonIslemGuncelle!.Value.G.GiderTuru);
    }

    [Fact]
    public async Task Kaynaktan_gelen_tur_salt_okunur_ve_degistirilmeden_gonderilir()
    {
        var api = new SahteApi();
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        vm.Duzenle(Islem(7, GiderTurleri.KrediTaksidi));

        Assert.True(vm.GiderTuruSaltOkunur);
        Assert.Equal(GiderTuruListesi.Ad(GiderTurleri.KrediTaksidi), vm.SeciliGiderTuru.Ad);
        await vm.KaydetCommand.ExecuteAsync(null);
        // Kaynağın türü seçilebilir listede değildir: alan gönderilmez, sunucu kayıtlı türü korur.
        Assert.Null(api.SonIslemGuncelle!.Value.G.GiderTuru);
    }

    [Fact]
    public void Listede_satirin_tur_adi_gorunur()
    {
        Assert.Equal("Türü belirlenmemiş", IslemlerViewModel.GiderTuruAdi(Islem(1)));
        Assert.Equal("Maaş", IslemlerViewModel.GiderTuruAdi(Islem(2, GiderTurleri.Maas)));
        Assert.Equal("Kredi taksidi", IslemlerViewModel.GiderTuruAdi(Islem(3, GiderTurleri.KrediTaksidi)));
    }

    [Fact]
    public async Task Tur_suzgeci_istege_gecer()
    {
        var api = new SahteApi();
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        await vm.YukleAsync();
        Assert.Null(api.SonFiltreGiderTuru);
        Assert.Equal("Tüm türler", vm.SeciliFiltreGiderTuru.Ad);
        Assert.Equal("Tüm türler", vm.FiltreGiderTurleri[0].Ad);
        Assert.Equal(GiderTurleri.BelirlenmemisSuzgeci, vm.FiltreGiderTurleri[1].Kod);
        Assert.Equal(GiderTuruListesi.Tumu, vm.FiltreGiderTurleri.Skip(2).Select(s => s.Kod));

        await vm.SecFiltreGiderTuruCommand.ExecuteAsync(vm.FiltreGiderTurleri.Single(s => s.Kod == GiderTurleri.PosKomisyonu));
        Assert.Equal(GiderTurleri.PosKomisyonu, api.SonFiltreGiderTuru);
        Assert.Contains(GiderTuruListesi.Ad(GiderTurleri.PosKomisyonu), vm.FiltreOzet);

        await vm.SecFiltreGiderTuruCommand.ExecuteAsync(vm.FiltreGiderTurleri[1]);
        Assert.Equal(GiderTurleri.BelirlenmemisSuzgeci, api.SonFiltreGiderTuru);

        await vm.SecFiltreGiderTuruCommand.ExecuteAsync(vm.FiltreGiderTurleri[0]);
        Assert.Null(api.SonFiltreGiderTuru);
    }

    [Fact]
    public async Task Turunu_degistir_basarida_satiri_yeniler()
    {
        var api = new SahteApi { IslemlerListe = [Islem(1), Islem(2, GiderTurleri.Maas)] };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        await vm.YukleAsync();
        var satir = vm.Islemler.Single(i => i.Id == 1);

        await vm.GiderTuruDegistirCommand.ExecuteAsync(new GiderTuruDegisimi(satir, Secenek(GiderTurleri.PosKomisyonu)));

        Assert.Equal((1, GiderTurleri.PosKomisyonu, 3), (api.SonGiderTuruDegistir!.Value.Id, api.SonGiderTuruDegistir.Value.Govde.GiderTuru, api.SonGiderTuruDegistir.Value.Govde.Surum));
        var yeni = vm.Islemler.Single(i => i.Id == 1);
        Assert.Equal((GiderTurleri.PosKomisyonu, 4), (yeni.GiderTuru, yeni.Surum));
        Assert.Equal(GiderTurleri.Maas, vm.Islemler.Single(i => i.Id == 2).GiderTuru);
        Assert.Equal("Gider türü değiştirildi.", vm.Mesaj);
        Assert.Null(vm.Hata);

        // "Türü belirlenmemiş" seçimi türü temizler: boş dize gider.
        await vm.GiderTuruDegistirCommand.ExecuteAsync(new GiderTuruDegisimi(yeni, Secenek("")));
        Assert.Equal("", api.SonGiderTuruDegistir!.Value.Govde.GiderTuru);
        Assert.Null(vm.Islemler.Single(i => i.Id == 1).GiderTuru);
    }

    [Fact]
    public async Task Turunu_degistir_ekstreden_gelen_kayitta_da_calisir()
    {
        var api = new SahteApi { IslemlerListe = [Islem(1) with { EkstreKayitId = 9 }] };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        await vm.YukleAsync();

        await vm.GiderTuruDegistirCommand.ExecuteAsync(new GiderTuruDegisimi(vm.Islemler[0], Secenek(GiderTurleri.BankaMasrafi)));

        Assert.Equal(1, api.GiderTuruDegistirCagri);
        Assert.Equal(GiderTurleri.BankaMasrafi, vm.Islemler[0].GiderTuru);
    }

    [Fact]
    public async Task Turunu_degistir_cakismada_listeyi_yeniler_ve_iletiyi_gosterir()
    {
        const string mesaj = "Bu gider başka bir yerde değişti. Listeyi yenileyip yeniden deneyin.";
        var api = new SahteApi { IslemlerListe = [Islem(1)], GiderTuruDegistirHatasi = new KasaApiException(HttpStatusCode.Conflict, mesaj) };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        await vm.YukleAsync();
        var once = api.IslemlerCagri;

        await vm.GiderTuruDegistirCommand.ExecuteAsync(new GiderTuruDegisimi(vm.Islemler[0], Secenek(GiderTurleri.Fatura)));

        Assert.Equal(mesaj, vm.Hata);
        Assert.True(api.IslemlerCagri > once, "Çakışmada liste güncel kayıtlarla yenilenmeli.");
        Assert.Null(vm.Islemler[0].GiderTuru);
    }

    [Fact]
    public async Task Turunu_degistir_izleyicide_istek_gondermez()
    {
        var api = new SahteApi { IslemlerListe = [Islem(1)] };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac(Rol.Izleyici));
        await vm.YukleAsync();

        await vm.GiderTuruDegistirCommand.ExecuteAsync(new GiderTuruDegisimi(vm.Islemler[0], Secenek(GiderTurleri.Fatura)));

        Assert.Equal(0, api.GiderTuruDegistirCagri);
    }

    // ---- ekstre satırı ----
    private static readonly DateOnly EkstreGunu = new(2026, 9, 27);
    private static EkstreOkunanSatir EkstreSatiri(string onerilen) => new(1, 1, "27.09.2026 Hareket 1 100,00", EkstreGunu, "Hareket 1", 100m, "Cikis", onerilen, "Hareket", "TRY", []);
    private static EkstreBelgeDto Belge(params EkstreOkunanSatir[] satirlar) => new(1, 2, "Banka", "Akbank", "Ana hesap", null, "hesap.pdf", DateTimeOffset.UtcNow, [], satirlar, []);
    private static EkstreSatirEditor Satir(string onerilen = EkstreIslemTurleri.Gider)
    {
        var belge = Belge(EkstreSatiri(onerilen));
        var satir = new EkstreSatirEditor(belge.Satirlar[0], belge, [new(1, "MEZAT", true, 0, 0)], [], () => { });
        satir.DagilimTuru = satir.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Genel);
        return satir;
    }
    private static EkstreKuralOnerisi Oneri(string? tur, string? kaynak) =>
        new(1, "Oneri", ["Kural"], EkstreIslemTurleri.Gider, DagilimBicimleri.Genel, [], "Öneri", GiderTuru: tur, GiderTuruKaynagi: kaynak);

    [Fact]
    public void Ekstre_gider_satiri_oneriden_turu_ve_kaynagini_alir()
    {
        var satir = Satir();
        Assert.True(satir.GiderTuruGorunur);
        Assert.Equal("", satir.GiderTuru.Kod);
        Assert.Equal("", satir.GiderTuruKaynagiMetni);

        satir.Oneri = Oneri(GiderTurleri.PosKomisyonu, GiderTuruKaynaklari.Hafiza);

        Assert.Equal(GiderTurleri.PosKomisyonu, satir.GiderTuru.Kod);
        Assert.Equal("hafıza", satir.GiderTuruKaynagiMetni);
        Assert.Equal(GiderTurleri.PosKomisyonu, satir.Yaz().GiderTuru);
    }

    [Theory]
    [InlineData(GiderTuruKaynaklari.Kural, "kural")]
    [InlineData(GiderTuruKaynaklari.Hafiza, "hafıza")]
    [InlineData(GiderTuruKaynaklari.YapayZeka, "yapay zekâ")]
    [InlineData(GiderTuruKaynaklari.Aciklama, "ekstre açıklaması")]
    public void Oneri_kaynagi_kisa_yazilir(string kaynak, string beklenen)
    {
        var satir = Satir();
        satir.Oneri = Oneri(GiderTurleri.BankaMasrafi, kaynak);
        Assert.Equal(beklenen, satir.GiderTuruKaynagiMetni);
    }

    [Fact]
    public void Elle_secilen_tur_oneriyle_ezilmez_ve_kaynak_yazisi_kalkar()
    {
        var satir = Satir();
        satir.Oneri = Oneri(GiderTurleri.PosKomisyonu, GiderTuruKaynaklari.Kural);
        satir.GiderTuru = GiderTuruSecimi.Secenekler.Single(s => s.Kod == GiderTurleri.Maas);
        Assert.Equal("", satir.GiderTuruKaynagiMetni);

        satir.Oneri = Oneri(GiderTurleri.Fatura, GiderTuruKaynaklari.YapayZeka);

        Assert.Equal(GiderTurleri.Maas, satir.GiderTuru.Kod);
        Assert.Equal(GiderTurleri.Maas, satir.Yaz().GiderTuru);
    }

    [Fact]
    public void Turu_olmayan_gider_satiri_bos_dize_gonderir()
    {
        var satir = Satir();
        Assert.Equal("", satir.Yaz().GiderTuru);
        satir.Oneri = Oneri(null, null);
        Assert.Equal("", satir.Yaz().GiderTuru);
    }

    [Fact]
    public void Gider_disi_ekstre_satiri_turu_gondermez()
    {
        var belge = Belge(EkstreSatiri(EkstreIslemTurleri.Gelir));
        var gelir = new EkstreSatirEditor(belge.Satirlar[0], belge, [new(1, "MEZAT", true, 0, 0)], [], () => { });
        gelir.DagilimTuru = gelir.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Genel);
        gelir.Oneri = Oneri(GiderTurleri.PosKomisyonu, GiderTuruKaynaklari.Kural);

        Assert.False(gelir.GiderTuruGorunur);
        Assert.Null(gelir.Yaz().GiderTuru);

        // Satır gider türüne çevrilince seçim görünür ve gider satırı olarak gönderilir.
        gelir.IslemTuru = gelir.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.Gider);
        gelir.DagilimTuru = gelir.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Genel);
        Assert.True(gelir.GiderTuruGorunur);
        Assert.Equal(GiderTurleri.PosKomisyonu, gelir.Yaz().GiderTuru);
        gelir.IslemTuru = gelir.IslemTurleri.Single(t => t.Kod == EkstreIslemTurleri.Gelir);
        gelir.DagilimTuru = gelir.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Genel);
        Assert.False(gelir.GiderTuruGorunur);
        Assert.Null(gelir.Yaz().GiderTuru);
    }

    [Fact]
    public void Hatirlanan_kural_yalniz_gider_kuralinda_turu_tasir()
    {
        var belge = Belge(EkstreSatiri(EkstreIslemTurleri.Gider));
        var satir = Satir();
        satir.GiderTuru = GiderTuruSecimi.Secenekler.Single(s => s.Kod == GiderTurleri.KargoNakliye);
        Assert.Equal(GiderTurleri.KargoNakliye, satir.HatirlanacakKural(belge).GiderTuru);

        satir.GiderTuru = GiderTuruSecimi.Secenekler[0];
        Assert.Equal("", satir.HatirlanacakKural(belge).GiderTuru);

        var gelirBelgesi = Belge(EkstreSatiri(EkstreIslemTurleri.Gelir));
        var gelir = new EkstreSatirEditor(gelirBelgesi.Satirlar[0], gelirBelgesi, [new(1, "MEZAT", true, 0, 0)], [], () => { });
        gelir.DagilimTuru = gelir.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Genel);
        Assert.Null(gelir.HatirlanacakKural(gelirBelgesi).GiderTuru);
    }

    [Fact]
    public void Kural_formunda_tur_yalniz_gider_kuralinda_secilir()
    {
        Assert.True(GiderTuruSecimi.KuralTuruSecilir(EkstreIslemTurleri.Gider));
        Assert.False(GiderTuruSecimi.KuralTuruSecilir(EkstreIslemTurleri.Gelir));
        Assert.False(GiderTuruSecimi.KuralTuruSecilir(EkstreIslemTurleri.Atla));
        Assert.False(GiderTuruSecimi.KuralTuruSecilir(EkstreIslemTurleri.KartHarcama));
        Assert.False(GiderTuruSecimi.KuralTuruSecilir(null));
        Assert.Equal(GiderTurleri.Fatura, GiderTuruSecimi.KuralTuru(EkstreIslemTurleri.Gider, GiderTuruSecimi.Secenekler.Single(s => s.Kod == GiderTurleri.Fatura)));
        Assert.Equal("", GiderTuruSecimi.KuralTuru(EkstreIslemTurleri.Gider, null));
        Assert.Null(GiderTuruSecimi.KuralTuru(EkstreIslemTurleri.Gelir, GiderTuruSecimi.Secenekler[1]));
    }

    // ---- aylık tür dağılımı ----
    private static AylikRaporDto Aylik() => new(2026, 4, new List<KanalAylikDto>());
    private static GiderTuruRaporuDto Rapor(PosKalemiDto toplam, string? uyari = null)
    {
        var bos = new PosKalemiDto(0m, 0m, null);
        return new(2026, 4,
            [new GiderTuruSatiri(GiderTurleri.PosKomisyonu, GiderTuruListesi.Ad(GiderTurleri.PosKomisyonu), [new("MEZAT", 40m), new("TOPTAN", 10m)], 0m, 0m, 0m, 50m)],
            new PosOzetiDto(toplam, bos, bos), uyari);
    }

    [Fact]
    public async Task Aylik_tur_dagilimi_ayri_yuklenir_ve_satirlari_gelir()
    {
        var api = new SahteApi { AylikRapor = Aylik(), GiderTuruRaporu = Rapor(new PosKalemiDto(10000m, 185m, 0.0185m), "Dondurulmuş rapordan farklı.") };
        var vm = new AylikViewModel(api) { Yil = 2026, Ay = 4 };

        await vm.YukleAsync();

        Assert.Equal((2026, 4), api.GiderTurleriIstekleri.Single());
        var satir = Assert.Single(vm.GiderTuruSatirlari);
        Assert.Equal(GiderTurleri.PosKomisyonu, satir.Tur);
        Assert.Equal(new[] { "MEZAT", "TOPTAN" }, vm.GiderTuruKanalAdlari);
        Assert.Equal("Dondurulmuş rapordan farklı.", vm.GiderTuruUyarisi);
        Assert.Null(vm.GiderTuruHatasi);
    }

    [Fact]
    public async Task Aylik_tur_dagilimi_hatasi_raporu_bozmaz()
    {
        var api = new SahteApi { AylikRapor = Aylik(), GiderTurleriHatasi = new KasaApiException(HttpStatusCode.InternalServerError) };
        var vm = new AylikViewModel(api) { Yil = 2026, Ay = 4 };

        await vm.YukleAsync();

        Assert.NotNull(vm.Rapor);
        Assert.True(vm.VeriVar);
        Assert.Null(vm.Hata);
        Assert.False(string.IsNullOrWhiteSpace(vm.GiderTuruHatasi));
        Assert.Empty(vm.GiderTuruSatirlari);
    }

    [Fact]
    public async Task Aylik_rapor_hatasi_tur_dagilimini_bozmaz()
    {
        var api = new SahteApi { AylikGetir = (_, _) => Task.FromException<AylikRaporDto>(new KasaApiException(HttpStatusCode.InternalServerError)), GiderTuruRaporu = Rapor(new PosKalemiDto(0m, 0m, null)) };
        var vm = new AylikViewModel(api) { Yil = 2026, Ay = 4 };

        await vm.YukleAsync();

        Assert.NotNull(vm.Hata);
        Assert.Null(vm.GiderTuruHatasi);
        Assert.Single(vm.GiderTuruSatirlari);
    }

    [Fact]
    public async Task Aylik_ay_degisince_onceki_ayin_tur_dagilimi_kalkar()
    {
        var api = new SahteApi { AylikRapor = Aylik(), GiderTuruRaporu = Rapor(new PosKalemiDto(0m, 0m, null)) };
        var vm = new AylikViewModel(api) { Yil = 2026, Ay = 4 };
        await vm.YukleAsync();
        Assert.Single(vm.GiderTuruSatirlari);

        vm.Ay = 5;

        Assert.Empty(vm.GiderTuruSatirlari);
        Assert.Null(vm.PosOzetiMetni);
    }

    [Fact]
    public async Task Pos_ozeti_metni_oranla_yazilir()
    {
        var api = new SahteApi { AylikRapor = Aylik(), GiderTuruRaporu = Rapor(new PosKalemiDto(10000m, 1250m, 0.0185m)) };
        var vm = new AylikViewModel(api) { Yil = 2026, Ay = 4 };
        await vm.YukleAsync();
        Assert.Equal($"POS komisyonu: {Bicim.Tl(1250m)} ₺, kart satışının %1,85'si", vm.PosOzetiMetni);

        // Oran yoksa (brüt kart satışı yok) yalnız tutar yazılır.
        api.GiderTuruRaporu = Rapor(new PosKalemiDto(0m, 40m, null));
        await vm.YukleAsync();
        Assert.Equal($"POS komisyonu: {Bicim.Tl(40m)} ₺", vm.PosOzetiMetni);

        // Ay hiç POS verisi taşımıyorsa satır gösterilmez.
        api.GiderTuruRaporu = Rapor(new PosKalemiDto(0m, 0m, null));
        await vm.YukleAsync();
        Assert.Null(vm.PosOzetiMetni);
    }
}
