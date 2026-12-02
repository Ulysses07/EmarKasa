using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

public partial class EkstreAktarmaTests
{
    private static readonly DateOnly Tarih = new(2026, 9, 27);
    private static EkstreOkunanSatir Satir(int no, string para = "TRY") => new(no, 1, $"27.09.2026 Hareket {no} 100,00", Tarih, $"Hareket {no}", 100m, "Cikis", "Gider", "Hareket", para, []);
    private static void Sec(EkstreSatirEditor s) { s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel"); s.Secili = true; }
    private static EkstreBelgeDto Belge() => new(1, 2, "Banka", "Akbank", "Ana hesap", null, "hesap.pdf", DateTimeOffset.UtcNow, [], [Satir(1), Satir(2)], []);
    private static async Task<(EkstreAktarmaViewModel Vm, Sahte Api, AuthViewModel Auth)> Hazir(Sahte? api = null, Rol rol = Rol.Editor, FinansTakipTests.Sahte? takip = null)
    {
        api ??= new();
        var auth = new AuthViewModel(new SahteApi()) { AktifRol = rol };
        var vm = new EkstreAktarmaViewModel(api, new SahteApi { KanallarListe = [new(1, "MEZAT", true, 0, 0), new(2, "PERAKENDE", true, 1, 0)] }, takip ?? new FinansTakipTests.Sahte(), auth);
        await vm.YukleAsync();
        await vm.BelgeAcAsync(1);
        return (vm, api, auth);
    }
    /// <summary>Banka seçenekleri sunucudan gelir (tek kaynak; istemcide kopya ya da yedek liste yok). Uç yoksa (eski sunucu) ya da
    /// hata verirse liste boş kalır, ileti nedenini söyler, PDF seçimi başlamaz; geçmiş ve açık belge yine yüklenir. Seçili banka
    /// yenilemede korunur.</summary>
    [Fact]
    public async Task Bankalar_sunucudan_gelir_alinamazsa_anlasilir_hata_ve_yukleme_kapali()
    {
        var (vm, api, _) = await Hazir();
        Assert.Equal(api.BankaListesi.Select(b => (b.Kod, b.Ad)), vm.Bankalar.Select(b => (b.Kod, b.Ad)));
        vm.Banka = vm.Bankalar[2];
        await vm.YukleAsync();
        Assert.Equal(("Isbank", "İş Bankası"), (vm.Banka!.Kod, vm.Banka.Ad));

        static EkstreAktarmaViewModel Yeni(Sahte api) => new(api, new SahteApi(), new FinansTakipTests.Sahte(), new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor });
        var vm2 = Yeni(new Sahte { BankaHatasi = new KasaApiException(HttpStatusCode.NotFound), Liste = [new(3, 0, "Banka", "QNB", "Ana", null, "3.pdf", DateTimeOffset.UtcNow, 1, 0)] });
        await vm2.YukleAsync();
        Assert.Empty(vm2.Bankalar);
        Assert.StartsWith("Banka listesi alınamadı: sunucu banka listesini vermiyor", vm2.Hata);
        Assert.Single(vm2.Gecmis);
        Assert.True(vm2.VeriHazir);
        vm2.Kaynak = vm2.Kaynaklar.Single(x => x.Kod == "Banka");
        vm2.HesapAdi = "Ana";
        vm2.Hata = null;
        Assert.Null(vm2.YuklemeSecimi());
        Assert.StartsWith("Banka listesi sunucudan alınamadı", vm2.Hata);

        var vm3 = Yeni(new Sahte { BankaHatasi = new KasaApiException(HttpStatusCode.InternalServerError, izKimligi: "0HN7ABCDEF") });
        await vm3.YukleAsync();
        Assert.Empty(vm3.Bankalar);
        Assert.StartsWith("Banka listesi alınamadı; belge yüklenemez. Sunucu işlemi tamamlayamadı.", vm3.Hata);

        // Oturum sonu bütün yüklemeyi durdurur (liste boş, iletisi oturum iletisidir).
        var vm4 = Yeni(new Sahte { BankaHatasi = new KasaApiException(HttpStatusCode.Unauthorized) });
        await vm4.YukleAsync();
        Assert.False(vm4.VeriHazir);
        Assert.Equal("Oturumunuz sona erdi. Yeniden giriş yapın.", vm4.Hata);
    }
    [Fact]
    public async Task Butun_satirlar_gorunur_hicbiri_secili_degil_yukleme_para_kaydetmez()
    {
        var (vm, api, _) = await Hazir();
        Assert.Equal(2, vm.Satirlar.Count);
        Assert.All(vm.Satirlar, s => Assert.False(s.Secili));
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);
        Assert.Empty(api.KaydetIstekleri);
        vm.Kaynak = vm.Kaynaklar.Single(x => x.Kod == "Banka");
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Son 1234";
        var secim = vm.YuklemeSecimi()!;
        await vm.PdfYukleAsync([1, 2], "dosya.pdf", secim);
        Assert.Equal(1, api.YuklemeSayisi);
        Assert.Empty(api.KaydetIstekleri);
        Assert.All(vm.Satirlar, s => Assert.False(s.Secili));
    }
    /// <summary>Seçimsiz önizleme yerel doğrulamadır: istek gitmez, ileti düğmenin altındaki hatalardadır (sayfa başındaki Hata'da değil).</summary>
    [Fact]
    public async Task Secimsiz_onizleme_istek_gondermez_yerel_dogrulama_iletisini_gosterir()
    {
        var (vm, api, _) = await Hazir();
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);
        Assert.StartsWith("Kaydedilecek en az bir satırı seçin", Assert.Single(vm.OnizlemeHatalari).Metin);
        Assert.Null(vm.Hata);
    }
    [Fact]
    public async Task Yalniz_secilen_duzeltilen_satirlar_onaydan_sonra_kaydedilir()
    {
        var (vm, api, _) = await Hazir();
        var s = vm.Satirlar[1];
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel");
        s.Secili = true;
        s.TutarMetni = "123,45";
        s.Aciklama = "Düzeltilmiş hareket";
        await vm.OnizleCommand.ExecuteAsync(null);
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Empty(api.KaydetIstekleri);
        vm.Onay = true;
        await vm.KaydetCommand.ExecuteAsync(null);
        var kayit = Assert.Single(api.KaydetIstekleri);
        var y = Assert.Single(kayit.Satirlar);
        Assert.Equal(2, y.SatirNo);
        Assert.Equal(123.45m, y.Tutar);
        Assert.Equal("Düzeltilmiş hareket", y.Aciklama);
        Assert.Equal("ozet", kayit.OnizlemeOzeti);
        Assert.All(vm.Satirlar, r => Assert.False(r.Secili));
        Assert.False(vm.OnizlemeVar);
    }
    [Theory]
    [InlineData("tutar")]
    [InlineData("secim")]
    [InlineData("pay")]
    public async Task Form_ve_alt_kanal_degisiklikleri_eski_onayi_gecersiz_kilar(string alan)
    {
        var (vm, api, _) = await Hazir();
        var s = vm.Satirlar[0];
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel");
        s.Secili = true;
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Esit");
        s.PayEkle();
        s.Paylar[0].Kanal = vm.Kanallar[0];
        await vm.OnizleCommand.ExecuteAsync(null);
        vm.Onay = true;
        if (alan == "tutar")
            s.TutarMetni = "50";
        else if (alan == "secim")
            vm.Satirlar[1].Secili = true;
        else
            s.Paylar[0].Kanal = vm.Kanallar[1];
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Empty(api.KaydetIstekleri);
        Assert.False(vm.OnizlemeVar);
        Assert.False(vm.Onay);
    }
    [Fact]
    public async Task Ag_hatasi_ayni_istek_anahtari_ve_onizlemeyle_tekrarlanir()
    {
        var (vm, api, _) = await Hazir();
        Sec(vm.Satirlar[0]);
        api.KaydetHata = true;
        await vm.OnizleCommand.ExecuteAsync(null);
        vm.Onay = true;
        await vm.KaydetCommand.ExecuteAsync(null);
        api.KaydetHata = false;
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Equal(2, api.KaydetIstekleri.Count);
        Assert.Equal(api.KaydetIstekleri[0], api.KaydetIstekleri[1]);
        Assert.NotEqual(Guid.Empty, api.KaydetIstekleri[0].IstekId);
    }
    [Fact]
    public async Task Benzer_kayit_uyarisi_ek_onay_gerektirir()
    {
        var (vm, api, _) = await Hazir(new() { TekrarGerekli = true });
        Sec(vm.Satirlar[0]);
        await vm.OnizleCommand.ExecuteAsync(null);
        vm.Onay = true;
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Empty(api.KaydetIstekleri);
        vm.TekrarOnay = true;
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.True(Assert.Single(api.KaydetIstekleri).TekrarOnay);
    }
    [Fact]
    public async Task Geciken_onizleme_form_degisince_gosterilmez()
    {
        var bekle = new TaskCompletionSource<EkstreOnizlemeDto>();
        var (vm, api, _) = await Hazir(new() { OnizlemeYaniti = bekle.Task });
        Sec(vm.Satirlar[0]);
        var islem = vm.OnizleCommand.ExecuteAsync(null);
        vm.Satirlar[0].TutarMetni = "20";
        bekle.SetResult(new("eski", -100, [], [], false));
        await islem;
        Assert.False(vm.OnizlemeVar);
        // Sessizce dönülmez: düğmenin altında nedeni yazar.
        Assert.Contains("satırlar değişti", Assert.Single(vm.OnizlemeHatalari).Metin);
    }
    [Fact]
    public async Task Geciken_kayit_sonucu_yeni_oturuma_tasinmaz()
    {
        var bekle = new TaskCompletionSource<EkstreBelgeDto>();
        var (vm, api, auth) = await Hazir(new() { KayitYaniti = bekle.Task });
        Sec(vm.Satirlar[0]);
        await vm.OnizleCommand.ExecuteAsync(null);
        vm.Onay = true;
        var islem = vm.KaydetCommand.ExecuteAsync(null);
        auth.OturumSurumu++;
        bekle.SetResult(Belge());
        await islem;
        Assert.Null(vm.Belge);
        Assert.Empty(vm.Satirlar);
        Assert.Empty(vm.Gecmis);
        Assert.Null(vm.Mesaj);
    }
    [Theory]
    [InlineData(Rol.Izleyici)]
    [InlineData(Rol.Alici)]
    public async Task Editor_disinda_liste_ve_mutasyon_yok(Rol rol)
    {
        var (vm, api, _) = await Hazir(rol: rol);
        await vm.OnizleCommand.ExecuteAsync(null);
        await vm.KaydetCommand.ExecuteAsync(null);
        Assert.Equal(0, api.ListeSayisi);
        Assert.Equal(0, api.BelgeSayisi);
        Assert.Empty(api.KaydetIstekleri);
        Assert.DoesNotContain(Bolum.EkstreAktar, SekmeModeli.Bolumler(rol));
    }
    [Theory]
    [InlineData("USD")]
    [InlineData("EUR")]
    public async Task Yabanci_para_secili_yapilsa_bile_yazilmaz(string para)
    {
        var (vm, api, _) = await Hazir(new() { Veri = Belge() with { Satirlar = [Satir(1, para)] } });
        Assert.False(vm.Satirlar[0].Secilebilir);
        Sec(vm.Satirlar[0]);
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);
        Assert.Contains("TL", Assert.Single(vm.OnizlemeHatalari).Metin);
    }
    [Theory]
    [InlineData("", "10")]
    [InlineData("2026-02-30", "10")]
    [InlineData("2026-09-27", "0")]
    [InlineData("2026-09-27", "-10")]
    [InlineData("2026-09-27", "10,001")]
    public async Task Eksik_ve_gecersiz_tarih_tutar_kullanici_duzeltmeden_yazilmaz(string tarih, string tutar)
    {
        var (vm, api, _) = await Hazir();
        var s = vm.Satirlar[0];
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel");
        s.Secili = true;
        s.TarihMetni = tarih;
        s.TutarMetni = tutar;
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);
        Assert.All(vm.OnizlemeHatalari, h => Assert.StartsWith("Satır 1:", h.Metin));
        Assert.NotEmpty(vm.OnizlemeHatalari);
    }
    [Theory]
    [InlineData("1.500")]
    [InlineData("25.000")]
    [InlineData("1.234,56")]
    [InlineData("1,234.56")]
    public void Gruplanmis_satir_tutari_ondalik_sanilmaz_hata_verir(string tutar)
    {
        var b = Belge();
        var row = new EkstreSatirEditor(b.Satirlar[0], b, [new(1, "MEZAT", true, 0, 0)], [], () => { });
        Sec(row);
        row.TutarMetni = tutar;
        var hata = Assert.Throws<DogrulamaHatasi>(() => row.Yaz());
        Assert.StartsWith("Satır 1: ", hata.Message);
        Assert.Contains("binlik", hata.Message);
    }
    [Theory]
    [InlineData("1500,00", "1500")]
    [InlineData("1500.5", "1500.5")]
    [InlineData("100,00", "100")]
    public void Gruplanmamis_satir_tutari_okunur(string metin, string beklenen)
    {
        var b = Belge();
        var row = new EkstreSatirEditor(b.Satirlar[0], b, [new(1, "MEZAT", true, 0, 0)], [], () => { });
        Sec(row);
        row.TutarMetni = metin;
        Assert.Equal(decimal.Parse(beklenen, System.Globalization.CultureInfo.InvariantCulture), row.Yaz().Tutar);
    }
    [Fact]
    public async Task Aktif_kayitli_satir_secilemez_iptal_edilmis_satir_secilir()
    {
        var k = new EkstreKayitDto(7, 1, Tarih, "Eski", 100, "Gider", "Genel", [], null, 5, null, null, false);
        var (vm, api, _) = await Hazir(new() { Veri = Belge() with { Kayitlar = [k] } });
        Assert.False(vm.Satirlar[0].Secilebilir);
        Sec(vm.Satirlar[0]);
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);
        api.Veri = api.Veri with { Kayitlar = [k with { Iptal = true }] };
        await vm.BelgeAcAsync(1);
        Assert.True(vm.Satirlar[0].Secilebilir);
        Assert.False(vm.Satirlar[0].Secili);
    }
    [Fact]
    public async Task Dosya_seciminde_degisen_kaynak_ve_oturum_yukleme_yapmaz()
    {
        var (vm, api, auth) = await Hazir();
        vm.Kaynak = vm.Kaynaklar[1];
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Ana";
        var secim = vm.YuklemeSecimi()!;
        vm.Banka = vm.Bankalar[1];
        await vm.PdfYukleAsync([1], "a.pdf", secim);
        Assert.Equal(0, api.YuklemeSayisi);
        vm.Banka = vm.Bankalar[0];
        auth.OturumSurumu++;
        await vm.PdfYukleAsync([1], "a.pdf", secim);
        Assert.Equal(0, api.YuklemeSayisi);
    }
    // maui-8: EkstreAktarmaPage.PdfSecAsync mantığı (yalnız PDF, 10 MB sınırı, seçim/okuma sırasında oturum koruması, okuma
    // hatası) EkstreAktarmaViewModel.PdfSecVeYukleAsync'te; sayfa yalnız dosya seçiciyi açar.
    private static Func<Task<SecilenDosya?>> Secici(string ad, byte[] icerik, Action? secerken = null)
        => () => { secerken?.Invoke(); return Task.FromResult<SecilenDosya?>(new(ad, () => Task.FromResult<Stream>(new MemoryStream(icerik)))); };
    [Fact]
    public async Task Pdf_secimi_yalniz_pdf_ve_10_mb_sinirini_kabul_eder_okuma_hatasini_gosterir()
    {
        var (vm, api, _) = await Hazir();
        vm.Kaynak = vm.Kaynaklar[1];
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Ana";
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("ekstre.png", [1]));
        Assert.Equal("Yalnız PDF ya da Excel (.xlsx, .xls) dosyası seçin.", vm.Hata);
        Assert.Equal(0, api.YuklemeSayisi);
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("buyuk.pdf", new byte[DosyaSecimKurallari.EnFazlaBayt + 1]));
        Assert.Equal("Dosya en fazla 10 MB olabilir.", vm.Hata);
        Assert.Equal(0, api.YuklemeSayisi);
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, () => Task.FromException<SecilenDosya?>(new IOException()));
        Assert.Equal("Dosya okunamadı. Kontrol edip yeniden seçin.", vm.Hata);
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, () => Task.FromResult<SecilenDosya?>(null));   // seçiciden vazgeçildi
        Assert.Equal(0, api.YuklemeSayisi);
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("EKSTRE.PDF", [1, 2, 3]));
        Assert.Equal(1, api.YuklemeSayisi);
        Assert.Equal((3, "EKSTRE.PDF"), (api.SonYukleme!.Value.Boyut, api.SonYukleme.Value.Ad));
        Assert.Null(vm.Hata);
    }
    /// <summary>docs/specs/2026-11-25-excel-yukleme.md: hatalı Excel'in satır satır listesi yükleme kartında kalır, belge değişmez; sonraki
    /// denemede ve oturum değişince kalkar. Örnek dosya indirilir.</summary>
    [Fact]
    public async Task Hatali_excel_nedenleriyle_yukleme_kartinda_kalir_ornek_dosya_iner()
    {
        var (vm, api, auth) = await Hazir();
        vm.Kaynak = vm.Kaynaklar[1];
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Ana";
        var belge = vm.Belge;
        api.YuklemeHatasi = new KasaApiException(System.Net.HttpStatusCode.UnprocessableEntity, "Excel dosyasında 2 hata var; düzeltilmeden işleme alınmadı.\nSatır 2: tarih boş.\nSatır 5: tutar boş.");
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("hareket.xlsx", [1]));
        Assert.Equal("Excel dosyasında 2 hata var; düzeltilmeden işleme alınmadı.\nSatır 2: tarih boş.\nSatır 5: tutar boş.", vm.YuklemeHatasi);
        Assert.Null(vm.Hata);
        Assert.Same(belge, vm.Belge);
        api.YuklemeHatasi = new HttpRequestException();
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("hareket.xlsx", [1]));
        Assert.Equal(Yurutucu.KayitBaglantiIletisi, vm.YuklemeHatasi);
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("hareket.xls", [1]));
        Assert.Null(vm.YuklemeHatasi);
        Assert.StartsWith("Belge okundu.", vm.Mesaj);
        using var hedef = new MemoryStream();
        Assert.Equal("ornek.xlsx", (await vm.SablonAsync(hedef))!.DosyaAdi);
        Assert.Equal(1, hedef.Length);
        api.YuklemeHatasi = new HttpRequestException();
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("hareket.xlsx", [1]));
        auth.OturumSurumu++;
        Assert.Null(vm.YuklemeHatasi);
    }
    [Fact]
    public async Task Pdf_secilirken_oturum_degisirse_yuklenmez_ve_hata_yazilmaz()
    {
        var (vm, api, auth) = await Hazir();
        vm.Kaynak = vm.Kaynaklar[1];
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Ana";
        await vm.PdfSecVeYukleAsync(vm.YuklemeSecimi()!, Secici("a.pdf", [1], () => auth.OturumSurumu++));
        Assert.Equal(0, api.YuklemeSayisi);
        Assert.Null(vm.Hata);
        await vm.YukleAsync();
        vm.Kaynak = vm.Kaynaklar[1];
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Ana";   // yeni oturumda yeniden
        var secim = vm.YuklemeSecimi()!;
        await vm.PdfSecVeYukleAsync(secim, () => { auth.OturumSurumu++; return Task.FromException<SecilenDosya?>(new IOException()); });
        Assert.Null(vm.Hata);                                                           // eski oturumun okuma hatası yeni oturuma yazılmaz
    }
    [Fact]
    public async Task Iptal_onayinda_eski_oturum_ve_eski_belge_satiri_gonderilmez()
    {
        var k = new EkstreKayitDto(7, 1, Tarih, "Eski", 100, "Gider", "Genel", [], null, 5, null, null, false);
        var (vm, api, auth) = await Hazir(new() { Veri = Belge() with { Kayitlar = [k] } });
        var s = vm.Kayitlar[0];
        var nesil = vm.OturumNesli;
        await vm.BelgeAcAsync(1);
        await vm.KayitIptalAsync(s, "Yanlış", nesil, 1); // aynı değerli DTO olsa da eski ekran onayı geçersiz.
        Assert.Equal(0, api.IptalSayisi);
        auth.OturumSurumu++;
        await vm.KayitIptalAsync(s, "Yanlış", nesil, 1);
        Assert.Equal(0, api.IptalSayisi);
    }
    [Fact]
    public void Kart_harcamasi_kanal_ister_iade_kaynak_paylarini_otomatik_alir()
    {
        var kart = FinansTakipTests.Sahte.OrnekKart() with { Harcamalar = [new(7, null, Tarih, "Kaynak", 100, 1, false, [new(2, "PERAKENDE", 100)])] };
        var b = Belge() with { Kaynak = "Kart", KartId = kart.Id, Satirlar = [Satir(1) with { OnerilenIslem = "KartHarcama" }] };
        var row = new EkstreSatirEditor(b.Satirlar[0], b, [new(1, "MEZAT", true, 0, 0)], [kart], () => { });
        Assert.Throws<DogrulamaHatasi>(() => row.Yaz());
        row.PayEkle();
        row.Paylar[0].Kanal = row.Kanallar[0];
        Assert.Equal("Esit", row.Yaz().DagilimTuru);
        row.IslemTuru = row.IslemTurleri.Single(x => x.Kod == "KartIade");
        row.KaynakHarcama = row.KaynakHarcamalar.Single();
        var g = row.Yaz();
        Assert.Equal(7, g.KaynakHarcamaId);
        Assert.Equal("Otomatik", g.DagilimTuru);
        Assert.Empty(g.Dagilimlar);
        Assert.Equal(100, g.Tutar);
    }
    [Fact]
    public async Task Ithal_islem_duzenlenmez_silinmez_ve_genel_gelir_ay_sonucuna_eklenir()
    {
        var api = new SahteApi { AylikRapor = new(2026, 9, [], 10, 20, 100) };
        var vm = new IslemlerViewModel(api, TestOturumu.Ac());
        var i = new IslemDto(2, Tarih, "PDF", 10, "", GiderTipi.Cari, null, EkstreKayitId: 9);
        vm.Duzenle(i);
        Assert.Equal(0, vm.DuzenId);
        await vm.SilCommand.ExecuteAsync(i);
        Assert.Null(api.SonIslemSil);
        Assert.Contains("Ekstre", vm.Hata);
        var rapor = new AylikViewModel(api);
        await rapor.YukleAsync();
        Assert.Equal(70, rapor.GenelAySonucu);
        Assert.True(rapor.GenelGelirVar);
    }
    [Fact]
    public async Task Banka_satirinda_genel_kasa_varsayilmaz_acik_secim_istenir()
    {
        var (vm, api, _) = await Hazir();
        var s = vm.Satirlar[0];
        Assert.Null(s.DagilimTuru);
        s.Secili = true;
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);
        Assert.Contains("dağılım", Assert.Single(vm.OnizlemeHatalari).Ileti);
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel");
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(EkstreKayitOzeti.GenelKasa, Assert.Single(vm.KanalEtkileri).Baslik);
    }
    [Fact]
    public async Task Pasif_yeni_karta_odeme_girilebilir_ve_belge_karti_formdan_bagimsiz_gosterilir()
    {
        var kart = FinansTakipTests.Sahte.OrnekKart() with { Aktif = false, Ad = "Pasif kart" };
        var (vm, api, _) = await Hazir(new() { Veri = Belge() with { Kaynak = "Kart", KartId = 1, Satirlar = [Satir(1) with { OnerilenIslem = "KartOdemesi" }] } }, takip: new() { Kart = kart });
        Assert.Single(vm.Kartlar);
        Assert.Contains("Pasif kart (#1)", vm.BelgeOzeti);
        vm.Satirlar[0].Secili = true;
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(1, api.OnizlemeSayisi);
        Assert.True(vm.OnizlemeVar);
    }
    [Fact]
    public async Task Eski_belge_sayfalamasi_kaynak_lookup_ile_bozulmaz()
    {
        EkstreBelgeOzetDto Ozet(int id) => new(id, 0, "Banka", "QNB", "Ana", null, $"{id}.pdf", DateTimeOffset.UtcNow, 1, 0);
        var api = new Sahte { Liste = Enumerable.Range(51, 50).Reverse().Select(Ozet).ToArray(), EskiListe = Enumerable.Range(1, 50).Reverse().Select(Ozet).ToArray() };
        var (vm, _, _) = await Hazir(api);
        Assert.True(vm.EskiBelgeVar);
        await vm.KaynakAcAsync(444);
        Assert.Equal(444, api.KaynakId);
        await vm.EskiBelgeleriYukleCommand.ExecuteAsync(null);
        Assert.Equal(51, api.SonBeforeId);
        Assert.Equal(100, vm.Gecmis.Select(g => g.Veri.Id).Distinct().Count());
        api.EskiListe = [];
        await vm.EskiBelgeleriYukleCommand.ExecuteAsync(null);
        Assert.Equal(1, api.SonBeforeId);
        Assert.False(vm.EskiBelgeVar);
    }
    [Fact]
    public async Task Geciken_kaynak_lookup_oturum_degistiginde_yansitilmaz()
    {
        var tcs = new TaskCompletionSource<EkstreBelgeDto>();
        var (vm, api, auth) = await Hazir(new() { KaynakYaniti = tcs.Task });
        var islem = vm.KaynakAcAsync(44);
        auth.OturumSurumu++;
        tcs.SetResult(Belge());
        await islem;
        Assert.Null(vm.Belge);
        Assert.Empty(vm.Kayitlar);
    }
    private sealed class Sahte : IEkstreAktarmaApi
    {
        public IReadOnlyList<EkstreKuralOnerisi> Oneriler = [];
        public Task<IReadOnlyList<EkstreKuralOnerisi>>? OneriYaniti;
        public Exception? KuralHatasi;
        public List<EkstreKuralDto> Kuralar = [];
        public List<(int? Id, EkstreKuralYaz Yaz)> KuralYazilari = [];
        public Task<IReadOnlyList<EkstreKuralDto>> EkstreKurallarAsync() => KuralHatasi is { } error ? Task.FromException<IReadOnlyList<EkstreKuralDto>>(error) : Task.FromResult<IReadOnlyList<EkstreKuralDto>>(Kuralar);
        public Task<EkstreKuralDto> EkstreKuralEkleAsync(EkstreKuralYaz g) { KuralYazilari.Add((null, g)); return Task.FromResult(new EkstreKuralDto(99, 1, g.Ad, g.Kaynak, g.Banka, g.AciklamaIcerir, g.Yon, g.IslemTuru, g.DagilimTuru, g.KanalIds, g.Aktif)); }
        public Task<EkstreKuralDto> EkstreKuralDuzenleAsync(int id, EkstreKuralYaz g) { KuralYazilari.Add((id, g)); return Task.FromResult(new EkstreKuralDto(id, g.Surum + 1, g.Ad, g.Kaynak, g.Banka, g.AciklamaIcerir, g.Yon, g.IslemTuru, g.DagilimTuru, g.KanalIds, g.Aktif)); }
        public Task<IReadOnlyList<EkstreKuralOnerisi>> EkstreOnerilerAsync(int id) => OneriYaniti ?? Task.FromResult(Oneriler);
        public IReadOnlyList<EkstreHafizaDto> Hafiza = [];
        public Exception? HafizaHatasi;
        public List<EkstreHafizaUnutYaz> Unutulanlar = [];
        public YapayZekaDurumDto? YzDurumu;
        public int YzOnizlemeSayisi;
        public YapayZekaOnizlemeDto YzOnizleme = new(1, 0, 2, ["1 | CIKIS | 100-1000 | [1] KARGO"], 0.0091m);
        public List<YapayZekaSorYaz> YzSorulari = [];
        public List<YapayZekaOlcumYaz> YzOlcumleri = [];
        public Func<YapayZekaSorYaz, YapayZekaSonucDto> YzSorYaniti = _ => new(0, 0, 0, 0, null);
        public Func<YapayZekaOlcumYaz, YapayZekaOlcumDto> YzOlcumYaniti = _ => throw new NotSupportedException();
        public Task<YapayZekaDurumDto> YapayZekaDurumuAsync() => YzDurumu is { } d ? Task.FromResult(d) : Task.FromException<YapayZekaDurumDto>(new KasaApiException(HttpStatusCode.NotFound));
        public List<bool> YzOnizlemeBayraklari = [];
        public Task<YapayZekaOnizlemeDto> YapayZekaOnizlemeAsync(int id, bool yalnizSorulmamis = false) { YzOnizlemeSayisi++; YzOnizlemeBayraklari.Add(yalnizSorulmamis); return Task.FromResult(YzOnizleme); }
        public async Task<YapayZekaSonucDto> YapayZekaSorAsync(int id, YapayZekaSorYaz g) { YzSorulari.Add(g); await Task.CompletedTask; return YzSorYaniti(g); }
        public async Task<YapayZekaOlcumDto> YapayZekaOlcAsync(YapayZekaOlcumYaz g) { YzOlcumleri.Add(g); await Task.CompletedTask; return YzOlcumYaniti(g); }
        public List<int> ErpSilinenler = [];
        public Task ErpBelgeSilAsync(int id) { ErpSilinenler.Add(id); return Task.CompletedTask; }
        public Task<IReadOnlyList<EkstreHafizaDto>> EkstreHafizaAsync() => HafizaHatasi is { } h ? Task.FromException<IReadOnlyList<EkstreHafizaDto>>(h) : Task.FromResult(Hafiza);
        public Task EkstreHafizaUnutAsync(EkstreHafizaUnutYaz g) { Unutulanlar.Add(g); return Task.CompletedTask; }
        public IReadOnlyList<EkstreBankaDto> BankaListesi = [new("Vakifbank", "VakıfBank"), new("Akbank", "Akbank"), new("Isbank", "İş Bankası")];
        public Exception? BankaHatasi; public int BankaSayisi;
        public Task<IReadOnlyList<EkstreBankaDto>> EkstreBankalarAsync() { BankaSayisi++; return BankaHatasi is { } h ? Task.FromException<IReadOnlyList<EkstreBankaDto>>(h) : Task.FromResult(BankaListesi); }
        public EkstreBelgeDto Veri = Belge(); public int ListeSayisi, BelgeSayisi, YuklemeSayisi, OnizlemeSayisi, IptalSayisi;
        public bool KaydetHata, TekrarGerekli; public Task<EkstreOnizlemeDto>? OnizlemeYaniti; public Task<EkstreBelgeDto>? KayitYaniti, KaynakYaniti;
        public IReadOnlyList<EkstreBelgeOzetDto> Liste = [], EskiListe = []; public int? SonBeforeId, KaynakId;
        public List<EkstreKaydetYaz> KaydetIstekleri = [];
        public Task<IReadOnlyList<EkstreBelgeOzetDto>> EkstreBelgelerAsync(int? beforeId = null) { ListeSayisi++; SonBeforeId = beforeId; return Task.FromResult(beforeId is null ? Liste : EskiListe); }
        public Task<EkstreBelgeDto> EkstreBelgeAsync(int id) { BelgeSayisi++; return Task.FromResult(Veri); }
        public Task<EkstreBelgeDto> EkstreKaynakBelgeAsync(int kayitId) { KaynakId = kayitId; return KaynakYaniti ?? Task.FromResult(Veri); }
        public (int Boyut, string Ad)? SonYukleme;
        /// <summary>Verilirse sonraki yükleme bu hatayla düşer; bir kez.</summary>
        public Exception? YuklemeHatasi;
        public Task<EkstreBelgeDto> EkstreYukleAsync(byte[] b, string ad, string kaynak, string banka, string hesapAdi, int? kartId, CancellationToken ct = default)
        {
            YuklemeSayisi++;
            SonYukleme = (b.Length, ad);
            if (YuklemeHatasi is not { } hata)
                return Task.FromResult(Veri);
            YuklemeHatasi = null;
            return Task.FromException<EkstreBelgeDto>(hata);
        }
        public async Task<IndirmeBilgisi> EkstreSablonAsync(Stream hedef, CancellationToken ct = default) { await hedef.WriteAsync(new byte[] { 1 }, ct); return new("ornek.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", 1); }
        public async Task<IndirmeBilgisi> EkstreDosyaAsync(int id, Stream hedef, CancellationToken ct = default) { await hedef.WriteAsync(new byte[] { 1 }, ct); return new("belge.pdf", "application/pdf", 1); }
        public Task<EkstreOnizlemeDto> EkstreOnizlemeAsync(int id, EkstreKaydetYaz g) { OnizlemeSayisi++; return OnizlemeYaniti ?? Task.FromResult(new EkstreOnizlemeDto("ozet", -g.Satirlar.Sum(Etki), g.Satirlar.Select(s => new EkstreSatirOnizleme(s.SatirNo, s.Tarih, s.Aciklama, s.Tutar, s.IslemTuru, -Etki(s), [], [])).ToArray(), [], TekrarGerekli)); }
        // Sunucu gibi: mevcut kayıtla eşleştirme kasayı değiştirmez.
        private static decimal Etki(EkstreSatirYaz s) => s.IslemTuru == Kasa.Core.Kodlar.EkstreIslemTurleri.Eslestir ? 0 : s.Tutar;
        public Task<EkstreBelgeDto> EkstreKaydetAsync(int id, EkstreKaydetYaz g) { KaydetIstekleri.Add(g); if (KaydetHata) throw new HttpRequestException(); return KayitYaniti ?? Task.FromResult(Veri with { Surum = Veri.Surum + 1 }); }
        public List<EkstreYokSayYaz> YokSayIstekleri { get; } = [];
        public Func<EkstreYokSayYaz, EkstreBelgeDto>? YokSayYaniti;
        public int YenidenOkumaSayisi;
        public Task<EkstreBelgeDto> EkstreYokSayAsync(int id, EkstreYokSayYaz g)
        {
            YokSayIstekleri.Add(g);
            if (YokSayYaniti is not null)
                return Task.FromResult(Veri = YokSayYaniti(g));
            var kapali = Veri.YokSayilanlar ?? [];
            return Task.FromResult(Veri = Veri with { Surum = Veri.Surum + 1, YokSayilanlar = g.YokSay ? [.. kapali.Union(g.SatirNolar).Order()] : [.. kapali.Except(g.SatirNolar)] });
        }
        public Task<EkstreBelgeDto> EkstreYenidenOkuAsync(int id, EkstreYenidenOkuYaz g, CancellationToken ct = default) { YenidenOkumaSayisi++; return Task.FromResult(Veri = Veri with { Surum = Veri.Surum + 1 }); }
        public Task<EkstreBelgeDto> EkstreKayitIptalAsync(int id, int kayitId, EkstreIptalYaz g) { IptalSayisi++; return Task.FromResult(Veri); }
        public IReadOnlyList<EkstreEslesmeAdayiDto> Adaylar = []; public List<(int Id, EkstreEslesmeAdayiSorgu Sorgu)> AdaySorgulari = [];
        public Task<IReadOnlyList<EkstreEslesmeAdayiDto>> EkstreEslesmeAdaylariAsync(int id, EkstreEslesmeAdayiSorgu g) { AdaySorgulari.Add((id, g)); return Task.FromResult(Adaylar); }
    }
    // gap-coklu-giris-cift-sayim-mutabakat-1: 'Mevcut kayıtla eşleştir' satırı kanal dağılımı istemez, adayı seçilmeden yazılmaz;
    // adaylar satırın (düzenlenmiş) tarih ve tutarıyla sorulur, bu değerler değişince seçim kalkar.
    [Fact]
    public async Task Eslestir_satiri_aday_secilmeden_yazilmaz_secilince_hedefi_tasir()
    {
        var aday = new EkstreEslesmeAdayiDto("Gider", 42, Tarih.AddDays(-1), 100m, "Kargo", null, "MEZAT", 3);
        var (vm, api, _) = await Hazir(new() { Adaylar = [aday] });
        var s = vm.Satirlar[0];
        s.IslemTuru = s.IslemTurleri.Single(x => x.Kod == "Eslestir");
        s.Secili = true;
        Assert.True(s.EslesmeMi);
        Assert.False(s.DagilimGorunur);
        Assert.Contains("mevcut kaydı seçin", Assert.Throws<DogrulamaHatasi>(() => s.Yaz()).Message);
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal(0, api.OnizlemeSayisi);

        vm.SeciliSatir = s;
        await vm.EslesmeAdaylariniGetirCommand.ExecuteAsync(null);
        Assert.Equal((1, new EkstreEslesmeAdayiSorgu(Tarih, 100m)), Assert.Single(api.AdaySorgulari));
        s.SeciliAday = Assert.Single(s.EslesmeAdaylari);
        Assert.Contains("Gider #42", s.SeciliAday.Baslik);
        Assert.Contains("Alış #3", s.SeciliAday.Baslik);
        var g = s.Yaz();
        Assert.Equal(("Eslestir", "Eslesme", "Gider", (int?)42, (int?)null), (g.IslemTuru, g.DagilimTuru, g.EslesenKayitTuru, g.EslesenKayitId, g.KrediKartiId));
        Assert.Empty(g.Dagilimlar);
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Contains(new EkstreOzetSatiri("Mevcut kayıtla eşleştir", "1 satır · kasa etkisi yok", 0), vm.OzetToplamlari);
        Assert.False(vm.KanalEtkisiVar);

        // Tutar değişince adaylar yeniden sorulmalı; türden çıkınca bağ gönderilmez.
        s.TutarMetni = "90";
        Assert.Null(s.SeciliAday);
        Assert.Empty(s.EslesmeAdaylari);
        s.IslemTuru = s.IslemTurleri.Single(x => x.Kod == "Gider");
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel");
        Assert.Null(s.Yaz().EslesenKayitTuru);
    }
    [Fact]
    public async Task Kural_onerisi_hazirdir_kendiliginden_uygulanip_isaretlenir_elle_degistirileni_ezmez()
    {
        var oneriler = new EkstreKuralOnerisi[] { new(1, "Oneri", ["Kargo"], "Gider", "Esit", [1], "Kural"), new(2, "Celiski", ["A", "B"], null, null, [], "Çelişki") };
        var (vm, api, _) = await Hazir(new() { Oneriler = oneriler });
        await vm.KurallariYenileAsync();
        vm.OnerileriUygula();
        var s = vm.Satirlar[0];
        Assert.Equal("Esit", s.DagilimTuru?.Kod);
        Assert.Equal(1, Assert.Single(s.Paylar).Kanal?.Id);
        // Kesin kural önerisi hazırdır: kendiliğinden uygulanıp işaretlenir; çelişen öneri işaretlenmez.
        Assert.Equal([true, false], vm.Satirlar.Select(x => x.Secili));
        Assert.Empty(vm.Satirlar[1].Paylar);
        s.DagilimTuru = s.DagilimTurleri.Single(x => x.Kod == "Genel");
        vm.OnerileriUygula();
        Assert.Equal("Genel", s.DagilimTuru?.Kod);
        Assert.True(s.OneriyiUygula(toplu: false));
        Assert.Equal("Esit", s.DagilimTuru?.Kod);
        Assert.Empty(api.KaydetIstekleri);
    }

    [Fact]
    public async Task Geciken_kural_onerisi_oturum_degistiginde_yansitilmaz()
    {
        var (vm, api, auth) = await Hazir();
        var tcs = new TaskCompletionSource<IReadOnlyList<EkstreKuralOnerisi>>();
        api.OneriYaniti = tcs.Task;
        var pending = vm.KurallariYenileAsync();
        Assert.False(pending.IsCompleted);
        auth.OturumSurumu++;
        tcs.SetResult([new(1, "Oneri", ["Kargo"], "Gider", "Esit", [1], "Kural")]);
        await pending;
        Assert.Empty(vm.Satirlar);
        Assert.Empty(vm.Kurallar);
    }

    [Fact]
    public async Task Kural_agi_kesilince_belge_ve_elle_onizleme_kullanilabilir_kalir()
    {
        foreach (var error in new Exception[] { new KasaApiException(HttpStatusCode.NotFound), new HttpRequestException("Kural bağlantısı yok"), new TaskCanceledException("Zaman aşımı") })
        {
            var (vm, api, _) = await Hazir(new() { KuralHatasi = error });
            Assert.True(vm.VeriHazir);
            Assert.NotNull(vm.Belge);
            Assert.False(vm.KurallarDestekleniyor);
            Assert.NotEmpty(vm.KuralDurumu);
            Sec(vm.Satirlar[0]);
            await vm.OnizleCommand.ExecuteAsync(null);
            Assert.Equal(1, api.OnizlemeSayisi);
        }
    }

    [Fact]
    public async Task Hatirlanan_kural_sabit_tutar_kopyalamaz_ve_odeme_eslesmesini_reddeder()
    {
        var (vm, _, _) = await Hazir();
        var row = vm.Satirlar[0];
        row.DagilimTuru = row.DagilimTurleri.Single(t => t.Kod == "Ozel");
        row.Paylar.Add(new(row.Kanallar) { Kanal = row.Kanallar[0], Tutar = 100m });
        var rule = row.HatirlanacakKural(vm.Belge!);
        Assert.Equal(("Banka", "Akbank", "Cikis", "Esit"), (rule.Kaynak, rule.Banka, rule.Yon, rule.DagilimTuru));
        Assert.Equal(1, Assert.Single(rule.KanalIds));
        row.Paylar.Add(new(row.Kanallar) { Kanal = row.Kanallar[1], Tutar = 1m });
        Assert.Throws<DogrulamaHatasi>(() => row.HatirlanacakKural(vm.Belge!));
        row.IslemTuru = row.IslemTurleri.Single(t => t.Kod == "Eslestir");
        Assert.Throws<DogrulamaHatasi>(() => row.HatirlanacakKural(vm.Belge!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Windows_kural_formu_kapatirken_pasif_ve_bilinmeyen_secili_kanali_korur(bool bilinmiyor)
    {
        var (vm, _, _) = await Hazir();
        vm.Kanallar[0] = vm.Kanallar[0] with { Aktif = false };
        if (bilinmiyor)
            vm.Kanallar.RemoveAt(0);
        int[] originalIds = [1];
        var formChannels = vm.KuralFormKanallari(originalIds);
        // Windows formu bu seçenekleri işaretler ve kaydederken işaretli kimlikleri gönderir.
        var retainedIds = formChannels.Where(c => originalIds.Contains(c.Id)).Select(c => c.Id).ToArray();
        Assert.Equal(originalIds, retainedIds);
        Assert.False(formChannels.Single(c => c.Id == 1).Aktif);
        Assert.Contains(formChannels, c => c.Id == 2 && c.Aktif);
        Assert.DoesNotContain(vm.KuralFormKanallari([]), c => c.Id == 1);
    }

    [Fact]
    public void Eslesen_ve_alisa_devredilen_kayit_gecmiste_kasa_etkisiz_gorunur()
    {
        var eslesme = new EkstreKayitSatiri(new EkstreKayitDto(7, 1, Tarih, "Kargo", 100, "Eslestir", "Eslesme", [], null, null, null, null, false, EslesmeTuru: "KartHarcama", EslesmeId: 12, EslesmeDurumu: "Eslesti"));
        Assert.Contains("Mevcut kayıtla eşleşti (Kart harcaması #12)", eslesme.Ozet);
        Assert.Contains("Kasa etkisi yok", eslesme.Ozet);
        var yok = eslesme with { Veri = eslesme.Veri with { EslesmeDurumu = "KayitYok" } };
        Assert.Contains("silinmiş ya da iptal edilmiş", yok.Ozet);
        var devir = new EkstreKayitSatiri(new EkstreKayitDto(8, 2, Tarih, "PDF", 100, "Gider", "Genel", [], null, null, null, null, false, EslesmeTuru: "Gider", EslesmeId: 5, EslesmeDurumu: "Eslesti"));
        Assert.Contains("alış ödemesine bağlandı (Gider #5)", devir.Ozet);
        // Okunan satır listesinde eşleşmiş satır seçilemez ve durumunu gösterir.
        var b = Belge() with { Kayitlar = [eslesme.Veri] };
        var satir = new EkstreSatirEditor(b.Satirlar[0], b, [], [], () => { });
        Assert.False(satir.Secilebilir);
        Assert.EndsWith("· Mevcut kayıtla eşleşti (Kart harcaması #12)", satir.Ozet);
        Assert.Contains("Bağı kaldırmak için", satir.Uyarilar);
        Assert.Null(new EkstreSatirEditor(b.Satirlar[1], b, [], [], () => { }).EslesmeDurumu);
    }
}
