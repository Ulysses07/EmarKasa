using Kasa.App.Views;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core.Tests;

// Hareket penceresi (docs/specs/2026-11-26-ekstre-hareket-penceresi.md): hazır satırlar kendiliğinden işaretlenir; süzgeç üyeliği hesaplanınca
// donar; arama aynı satır nesnelerini gösterir.
public partial class EkstreAktarmaTests
{
    private static EkstreKuralOnerisi YzHazir(int no, string? dagilim = "Genel", bool hazir = true, string? neden = null) =>
        new(no, YapayZekaDurumlari.Oneri, [], EkstreIslemTurleri.Gider, dagilim, [], "Yapay zekâ (yüksek güven).", YapayZeka: new("Yuksek", "kargo", null, hazir, neden));

    [Fact]
    public async Task Hazir_satirlar_belge_acilinca_kendiliginden_isaretlenir()
    {
        var (vm, _, _) = await Hazir(new()
        {
            Veri = DurumBelgesi(Satir(1), Satir(2), Satir(3)),
            Oneriler = [HafizaOnerisi(1), YzHazir(2), YzHazir(3, dagilim: null, hazir: false, neden: "kanal seçin")],
        });
        Assert.Equal([true, true, false], vm.Satirlar.Select(s => s.Secili));
        Assert.Equal([true, true, false], vm.Satirlar.Select(s => s.KendiligindenIsaretlendi));
        Assert.Equal([null, null, "kanal seçin"], vm.Satirlar.Select(s => s.KontrolNedeni));
        Assert.Equal((2, 1, 0), (vm.HazirSayisi, vm.KontrolSayisi, vm.KapananSayisi));
        Assert.Equal("2 satır işaretli · Giriş +0,00 ₺ (0 satır) · Çıkış −200,00 ₺ (2 satır)", vm.SecimOzeti);
    }

    /// <summary>Ekran, hücrenin son bildirimindeki değeri gösterir: öneri doldurulduktan sonra neden, kaynak ve tür bildirimleri güncel değeri vermeli
    /// (görsel denemede hazır satırda "kontrol edin" kalıyordu). Belge türü önermediği için yapay zekânın türü varsayılandan farklıdır, etiket görünür.</summary>
    [Fact]
    public async Task Doldurma_sonrasi_bildirimler_guncel_degeri_verir()
    {
        var (vm, api, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1) with { OnerilenIslem = EkstreIslemTurleri.Atla }) });
        var s = vm.Satirlar[0];
        var son = new Dictionary<string, object?>();
        s.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(s.KontrolNedeni) or nameof(s.KaynakEtiketi) or nameof(s.TurKanalMetni))
                son[e.PropertyName] = typeof(EkstreSatirEditor).GetProperty(e.PropertyName)!.GetValue(s);
        };
        api.Oneriler = [YzHazir(1)];
        await vm.KurallariYenileAsync();
        Assert.True(s.Secili);
        Assert.Equal(((object?)null, (object?)"yapay zekâ", (object?)"Gider · Genel"), (son[nameof(s.KontrolNedeni)], son[nameof(s.KaynakEtiketi)], son[nameof(s.TurKanalMetni)]));
    }

    /// <summary>Kayıt özeti açıkken seçim değişirse özet düşer; panel boş kalmasın diye yenilenmesi gerektiği bildirilir.</summary>
    [Fact]
    public async Task Secim_degisince_ozetin_yenilenmesi_gerektigi_bildirilir()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1), Satir(2)), Oneriler = [YzHazir(1), YzHazir(2)] });
        await vm.OnizleCommand.ExecuteAsync(null);
        Assert.Equal((true, false), (vm.OnizlemeVar, vm.OnizlemeYenilenmeli));
        var bildirildi = false;
        vm.PropertyChanged += (_, e) => bildirildi |= e.PropertyName == nameof(vm.OnizlemeYenilenmeli);
        vm.Satirlar[1].Secili = false;
        Assert.Equal((false, true, true), (vm.OnizlemeVar, vm.OnizlemeYenilenmeli, bildirildi));
    }

    [Fact]
    public async Task Kaldirilan_isaret_yeniden_konmaz()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1)), Oneriler = [YzHazir(1)] });
        Assert.True(vm.Satirlar[0].Secili);
        vm.Satirlar[0].Secili = false;
        await vm.KurallariYenileAsync();
        Assert.False(vm.Satirlar[0].Secili);
    }

    [Fact]
    public async Task Elle_degisen_satir_kendiliginden_isaretlenmez()
    {
        var (vm, api, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1)) });
        vm.Satirlar[0].Aciklama = "Benim açıklamam";
        api.Oneriler = [HafizaOnerisi(1)];
        await vm.KurallariYenileAsync();
        Assert.Equal((false, false), (vm.Satirlar[0].Secili, vm.Satirlar[0].KendiligindenIsaretlendi));
    }

    [Fact]
    public async Task Suzgec_uyeligi_calisirken_degismez()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1), Satir(2)), Oneriler = [YzHazir(1, dagilim: null, hazir: false, neden: "kanal seçin"), YzHazir(2)] });
        var s = vm.Satirlar[0];
        vm.Suzgec = EkstreSuzgec.Kontrol;
        Assert.Equal([s], vm.Gorunenler);
        // Kullanıcı eksiği tamamlar: neden hemen kalkar ama satır çalışırken süzgeçten kaybolmaz.
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Genel);
        Assert.Null(s.KontrolNedeni);
        Assert.Equal([s], vm.Gorunenler);
        vm.SuzgecleriHesapla();
        Assert.Empty(vm.Gorunenler);
        vm.Suzgec = EkstreSuzgec.Hazir;
        Assert.Contains(s, vm.Gorunenler);
        // Elle tamamlanan satırın işaretini kullanıcı koyar.
        Assert.False(s.Secili);
        Assert.Equal((2, 0), (vm.HazirSayisi, vm.KontrolSayisi));
    }

    [Fact]
    public async Task Suzgec_ve_arama_ayni_satir_nesnelerini_gosterir()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1) with { Aciklama = "KARGO ÖDEMESİ" }, Satir(2) with { Aciklama = "ELEKTRIK FATURASI" }) });
        var kargo = vm.Satirlar[0];
        vm.SatiriAcKapat(kargo);
        vm.Arama = "kargo odemesi";
        Assert.Same(kargo, Assert.Single(vm.Gorunenler));
        Assert.Same(kargo, vm.SeciliSatir);
        vm.Arama = "fatura";
        Assert.Same(vm.Satirlar[1], Assert.Single(vm.Gorunenler));
        vm.Arama = "";
        Assert.Equal(vm.Satirlar, vm.Gorunenler);
        vm.Suzgec = EkstreSuzgec.Kapanan;
        Assert.Empty(vm.Gorunenler);
    }

    [Fact]
    public async Task Bos_belgede_sayilar_sifir()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi() });
        Assert.Equal((0, 0, 0), (vm.HazirSayisi, vm.KontrolSayisi, vm.KapananSayisi));
        Assert.Empty(vm.Gorunenler);
        Assert.Equal("Hiç satır işaretli değil.", vm.SecimOzeti);
    }

    [Fact]
    public async Task Suzgec_cipleri_sayilari_gosterir_ve_secer()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1), Satir(2)), Oneriler = [YzHazir(1), YzHazir(2, dagilim: null, hazir: false, neden: "kanal seçin")] });
        Assert.Equal(["Tümü 2", "Hazır 1", "Kontrol edin 1", "Kapanan 0"], vm.SuzgecCipleri.Select(c => c.Ad));
        Assert.Equal([true, false, false, false], vm.SuzgecCipleri.Select(c => c.Secili));
        vm.SuzgecSecCommand.Execute(vm.SuzgecCipleri[2]);
        Assert.Equal(EkstreSuzgec.Kontrol, vm.Suzgec);
        Assert.Equal([false, false, true, false], vm.SuzgecCipleri.Select(c => c.Secili));
        Assert.Same(vm.Satirlar[1], Assert.Single(vm.Gorunenler));
    }

    /// <summary>Belge açılınca (geçmişten, yüklemeyle, kaynağa gitmeyle) pencere istenir; sayfa yenilemesi istemez.</summary>
    [Fact]
    public async Task Belge_acilinca_pencere_istenir_yenilemede_istenmez()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1)) });
        var istek = 0;
        vm.PencereAcIstendi += (_, _) => istek++;
        await vm.BelgeAcAsync(1);
        Assert.Equal(1, istek);
        await vm.YukleAsync();
        Assert.Equal(1, istek);
        vm.Kaynak = vm.Kaynaklar.Single(k => k.Kod == "Banka");
        vm.Banka = vm.Bankalar[0];
        vm.HesapAdi = "Ana hesap";
        await vm.PdfYukleAsync([1], "a.pdf", vm.YuklemeSecimi()!);
        Assert.Equal(2, istek);
    }

    [Fact]
    public async Task Pencere_basligi_belgeyi_tek_satirda_soyler_uyarilar_ayri()
    {
        var (vm, _, _) = await Hazir(new() { Veri = DurumBelgesi(Satir(1), Satir(2)) with { Uyarilar = ["Birinci uyarı.", "İkinci uyarı."] } });
        Assert.Equal(vm.Belge!.DosyaAdi, vm.PencereBasligi);
        Assert.EndsWith(" · 2 hareket", vm.PencereAltBilgisi);
        Assert.DoesNotContain("\n", vm.PencereAltBilgisi);
        Assert.Equal(("Belge uyarıları (2)", "Birinci uyarı.\nİkinci uyarı."), (vm.BelgeUyarilariBasligi, vm.BelgeUyarilariMetni));
    }

    [Fact]
    public async Task Kapanan_satir_turu_yerine_sonucunu_gosterir()
    {
        var belge = DurumBelgesi(Satir(1), Satir(2), Satir(3)) with { Kayitlar = [Kayit(7, 1)], YokSayilanlar = [2] };
        var (vm, _, _) = await Hazir(new() { Veri = belge });
        Assert.Equal(["Kaydedildi", "Yok sayıldı", "Gider"], vm.Satirlar.Select(s => s.TurKanalMetni));
        await vm.YokSayAsync([vm.Satirlar[2]], true);
        Assert.Equal("Satır 3 yok sayıldı; kasa değişmedi. Kapanan süzgecinden geri alabilirsiniz.", vm.SatirMesaji);
    }

    /// <summary>Tablonun hücreleri: tür · kanal, doldurmanın kaynağı ve işaretli tutar (giriş +, çıkış −, belirsiz işaretsiz).</summary>
    [Fact]
    public async Task Tablo_hucreleri_tur_kanal_kaynak_ve_tutari_gosterir()
    {
        var (vm, _, _) = await Hazir(new()
        {
            Veri = DurumBelgesi(Satir(1), Satir(2), Satir(3) with { Yon = "Giris", OnerilenIslem = EkstreIslemTurleri.Gelir, Tutar = 1500m }, Satir(4) with { Yon = "Belirsiz", OnerilenIslem = EkstreIslemTurleri.Atla }),
            Oneriler = [HafizaOnerisi(1, dagilim: "Esit", kanallar: [2]), YzHazir(2), new(3, "Oneri", ["Satış"], EkstreIslemTurleri.Gelir, "Genel", [], "Kural"), Yok(4)],
        });
        Assert.Equal(["Gider · PERAKENDE", "Gider · Genel", "Gelir · Genel", "—"], vm.Satirlar.Select(s => s.TurKanalMetni));
        // Yapay zekâ belgenin türünü genel kasaya yazdı (varsayılan): etiket yok.
        Assert.Equal(["hafıza", "", "kural", ""], vm.Satirlar.Select(s => s.KaynakEtiketi));
        Assert.Equal(["−100,00", "−100,00", "+1.500,00", "100,00"], vm.Satirlar.Select(s => s.TutarGosterimi));
        var s = vm.Satirlar[1];
        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Esit);
        s.PayEkle();
        s.Paylar[0].Kanal = s.Kanallar[0];
        Assert.Equal("Gider · MEZAT", s.TurKanalMetni);
    }

    /// <summary>Web POS oranında kanal payı düzenleyicileri görünmez, dayanak etiketi görünür ve dayanak metnine bağlıdır; Eşit'e dönünce tersi.</summary>
    [Fact]
    public async Task Web_pos_oraninda_kanal_paylari_gizlenir_dayanak_gorunur()
    {
        GorunumOrtami.Kur();
        var (vm, _, _) = await WebPosVm(BankaBelgesi("Banka", AralikSatiri(1)), Ay((1, "TOPTAN", 1m), (2, "MEZAT", 1m)));
        var pencere = Pencere(vm);
        var s = vm.Satirlar[0];
        vm.SatiriAcKapat(s);
        bool PayVar() => pencere.GetVisualTreeDescendants().OfType<Label>().Any(l => l.Text?.StartsWith("Eşit: kanalları seçin") == true && Gorunur(l));
        Label? Dayanak() => pencere.GetVisualTreeDescendants().OfType<Label>().FirstOrDefault(l => l.Text?.Contains("web POS (girilen dönem") == true && Gorunur(l));

        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Esit);
        Assert.True(PayVar());
        Assert.Null(Dayanak());

        WebPosSec(s);
        await vm.WebPosAyiniYukleAsync(s);
        Assert.False(PayVar());
        Assert.Equal(s.WebPosDayanagi, Assert.IsType<Label>(Dayanak()).Text);

        s.DagilimTuru = s.DagilimTurleri.Single(d => d.Kod == DagilimBicimleri.Esit);
        Assert.True(PayVar());
        Assert.Null(Dayanak());
    }

    // ---- Kural formu: web POS oranı seçeneği (docs/specs/2026-12-01-webpos-komisyon-orani.md) ----

    private const string WebPosAdi = "Web POS oranına göre";
    private static EkstreKuralDto WebPosKurali() => new(7, 3, "Banka komisyonu", "Banka", null, "komisyon", "Cikis", EkstreIslemTurleri.Gider, DagilimBicimleri.WebPosOrani, [], true);
    private static Picker[] FormSecicileri(Page sayfa) => [.. sayfa.GetVisualTreeDescendants().OfType<Picker>().Where(p => p.Title != "Düzenlenecek kural")];
    private static Picker DagilimSecici(Page sayfa) => FormSecicileri(sayfa).Single(p => p.ItemsSource is EkstreSecenek[] o && o.Any(x => x.Kod == DagilimBicimleri.Genel || x.Kod == DagilimBicimleri.Esit));
    private static Picker TurSecici(Page sayfa) => FormSecicileri(sayfa).Single(p => p.ItemsSource is EkstreSecenek[] o && o.Any(x => x.Kod == EkstreIslemTurleri.Atla) && o.All(x => x.Kod != DagilimBicimleri.Genel));
    private static bool WebPosVar(Page sayfa) => ((EkstreSecenek[])DagilimSecici(sayfa).ItemsSource).Any(o => (o.Kod, o.Ad) == (DagilimBicimleri.WebPosOrani, WebPosAdi));

    private static async Task<EkstreKuralYaz> Kaydet(Page sayfa, Sahte api)
    {
        ((IButtonController)sayfa.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Kuralı kaydet")).SendClicked();
        for (var i = 0; i < 100 && api.KuralYazilari.Count == 0; i++)
            await Task.Delay(10);
        return Assert.Single(api.KuralYazilari).Yaz;
    }

    private static async Task<(EkstreAktarmaPage Sayfa, Sahte Api)> KuralSayfasi(params EkstreKuralDto[] kurallar)
    {
        GorunumOrtami.Kur();
        var (vm, api, _) = await Hazir(new() { Kuralar = [.. kurallar] });
        Assert.True(vm.KurallarDestekleniyor);
        return (new EkstreAktarmaPage(vm), api);
    }

    [Fact]
    public async Task Kural_formunda_web_pos_secenegi_yalniz_banka_gelir_ve_gider_icin_gorunur()
    {
        var (sayfa, _) = await KuralSayfasi();
        sayfa.KuralFormunuAc(new(Guid.Empty, 0, "Kural", "Banka", null, "komisyon", "Cikis", EkstreIslemTurleri.Gider, DagilimBicimleri.Genel, []));
        var tur = TurSecici(sayfa);
        EkstreSecenek Tur(string kod) => ((EkstreSecenek[])tur.ItemsSource).Single(o => o.Kod == kod);

        Assert.True(WebPosVar(sayfa));
        tur.SelectedItem = Tur(EkstreIslemTurleri.Gelir);
        Assert.True(WebPosVar(sayfa));
        tur.SelectedItem = Tur(EkstreIslemTurleri.Atla);
        Assert.False(WebPosVar(sayfa));

        var kaynak = FormSecicileri(sayfa).Single(p => p.ItemsSource is string[] k && k.Contains("Kart"));
        kaynak.SelectedItem = "Kart";
        Assert.False(WebPosVar(sayfa));
        kaynak.SelectedItem = "Banka";
        ((Picker)tur).SelectedItem = ((EkstreSecenek[])TurSecici(sayfa).ItemsSource).Single(o => o.Kod == EkstreIslemTurleri.Gider);
        Assert.True(WebPosVar(sayfa));
    }

    /// <summary>Düzeltilen gerileme: kayıtlı web POS kuralı düzenlenirken seçenek korunur (Genel'e düşmez) ve kayıt kanalsız gider.</summary>
    [Fact]
    public async Task Kayitli_web_pos_kurali_duzenlenirken_secenek_korunur_ve_kanalsiz_kaydedilir()
    {
        var kural = WebPosKurali();
        var (sayfa, api) = await KuralSayfasi(kural);
        sayfa.GetVisualTreeDescendants().OfType<Picker>().Single(p => p.Title == "Düzenlenecek kural").SelectedItem = kural;
        ((IButtonController)sayfa.GetVisualTreeDescendants().OfType<Button>().Single(b => b.Text == "Seçili kuralı düzenle")).SendClicked();

        var dagilim = DagilimSecici(sayfa);
        Assert.Equal(DagilimBicimleri.WebPosOrani, ((EkstreSecenek)dagilim.SelectedItem).Kod);
        var yaz = await Kaydet(sayfa, api);
        Assert.Equal(7, api.KuralYazilari.Single().Id);
        Assert.Equal((DagilimBicimleri.WebPosOrani, EkstreIslemTurleri.Gider), (yaz.DagilimTuru, yaz.IslemTuru));
        Assert.Empty(yaz.KanalIds);
    }

    [Fact]
    public async Task Yeni_kural_web_pos_secenegiyle_kanalsiz_kaydedilir()
    {
        var (sayfa, api) = await KuralSayfasi();
        sayfa.KuralFormunuAc(new(Guid.Empty, 0, "Yeni komisyon", "Banka", null, "komisyon", "Cikis", EkstreIslemTurleri.Gider, DagilimBicimleri.Esit, [1, 2]));
        var dagilim = DagilimSecici(sayfa);
        dagilim.SelectedItem = ((EkstreSecenek[])dagilim.ItemsSource).Single(o => o.Kod == DagilimBicimleri.WebPosOrani);

        var yaz = await Kaydet(sayfa, api);
        Assert.Null(api.KuralYazilari.Single().Id);
        Assert.Equal(DagilimBicimleri.WebPosOrani, yaz.DagilimTuru);
        Assert.Empty(yaz.KanalIds);
    }
}
