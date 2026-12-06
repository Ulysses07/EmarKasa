using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Kasa kontrolü sayfasının "Değişiklik geçmişi" bölümü (KS-04): sunucunun denetim listesi tarih ve kayıt türü süzgeciyle,
/// istenince (sayfa açılışında değil) ve imleçle sayfa sayfa okunur; yalnız editöre açıktır.</summary>
public class DegisiklikGecmisiTests
{
    private static AuthViewModel Auth(Rol rol = Rol.Editor) => new(new SahteApi()) { AktifRol = rol };
    private static DenetimOlayDto Olay(int id, string varlik = "Islem", string tur = "Degistir", string rol = "editor", string? gerekce = null)
        => new(id, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero).AddMinutes(id), rol, 1, null, tur, varlik, id.ToString(), null, null, gerekce, null, null, null);
    private static async Task<KasaKontrolViewModel> Vm(KasaKontrolVeAylikGiderTests.Sahte f, Rol rol = Rol.Editor)
    {
        var v = new KasaKontrolViewModel(f, Auth(rol));
        await v.YukleAsync();
        return v;
    }

    [Fact]
    public async Task Sayfa_acilisinda_gecmis_istenmez_varsayilan_aralik_son_yedi_gun_ve_tur_tumudur()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte();
        var v = await Vm(f);
        Assert.Empty(f.GecmisIstekleri);
        Assert.Equal((DateTime.Today.AddDays(-7), DateTime.Today), (v.GecmisBaslangic, v.GecmisBitis));
        Assert.Equal(KayitTuruSecenegi.Tumu, v.GecmisTur);
        Assert.Empty(v.DegisiklikGecmisi);
        Assert.Null(v.GecmisOzeti);
        Assert.False(v.GecmisDahaFazlaVar);
    }

    [Fact]
    public async Task Gecmisi_goster_aralik_ve_turu_sunucuya_verir_ve_yeniden_eskiye_listeler()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = [Olay(1, "Gelen"), Olay(2), Olay(3, "Islem", "Sil", gerekce: "Mükerrer"), Olay(4, "Kanal")] };
        var v = await Vm(f);
        v.GecmisBaslangic = new(2026, 11, 25);
        v.GecmisBitis = new(2026, 12, 2);
        v.GecmisTur = v.GecmisTurleri.Single(t => t.Varlik == "Islem");
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Equal(((DateOnly?)new DateOnly(2026, 11, 25), (DateOnly?)new DateOnly(2026, 12, 2), "Islem", (int?)null, (int?)KasaKontrolViewModel.GecmisSayfaBoyu), Assert.Single(f.GecmisIstekleri));
        Assert.Equal([3, 2], v.DegisiklikGecmisi.Select(s => s.Olay.Id));
        Assert.EndsWith("Silindi · Gider #3 · Editör #1", v.DegisiklikGecmisi[0].Baslik);
        Assert.Equal("Mükerrer", v.DegisiklikGecmisi[0].Ozet);
        Assert.Equal("2 değişiklik", v.GecmisOzeti);
        Assert.False(v.GecmisDahaFazlaVar);
    }

    [Fact]
    public async Task Tur_tumuyken_kayit_turu_gonderilmez()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = [Olay(1, "Gelen"), Olay(2)] };
        var v = await Vm(f);
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(f.GecmisIstekleri).Varlik);
        Assert.Equal(2, v.DegisiklikGecmisi.Count);
    }

    [Fact]
    public async Task Daha_fazla_son_satirin_kimligini_imlec_yapar_ve_goster_anindaki_suzgecle_devam_eder()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = Enumerable.Range(1, KasaKontrolViewModel.GecmisSayfaBoyu + 5).Select(i => Olay(i)).ToList() };
        var v = await Vm(f);
        v.GecmisTur = v.GecmisTurleri.Single(t => t.Varlik == "Islem");
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Equal(KasaKontrolViewModel.GecmisSayfaBoyu, v.DegisiklikGecmisi.Count);
        Assert.True(v.GecmisDahaFazlaVar);
        // Süzgeç sonradan oynatılsa da sonraki sayfa ilk sorguyla aynı süzgeçte kalır; liste karışmaz.
        v.GecmisTur = KayitTuruSecenegi.Tumu;
        v.GecmisBaslangic = new(2020, 1, 1);
        var son = v.DegisiklikGecmisi[^1].Olay.Id;
        await v.GecmisDahaFazlaCommand.ExecuteAsync(null);
        var ikinci = f.GecmisIstekleri[1];
        Assert.Equal(("Islem", (int?)son, (DateOnly?)DateOnly.FromDateTime(DateTime.Today.AddDays(-7))), (ikinci.Varlik, ikinci.OncekiId, ikinci.Baslangic));
        Assert.Equal(KasaKontrolViewModel.GecmisSayfaBoyu + 5, v.DegisiklikGecmisi.Count);
        Assert.Equal(v.DegisiklikGecmisi.Select(s => s.Olay.Id).Distinct().Count(), v.DegisiklikGecmisi.Count);
        Assert.Equal(1, v.DegisiklikGecmisi[^1].Olay.Id);
        Assert.False(v.GecmisDahaFazlaVar);
        Assert.Equal($"{KasaKontrolViewModel.GecmisSayfaBoyu + 5} değişiklik", v.GecmisOzeti);
    }

    [Fact]
    public async Task Yeni_sorgu_onceki_sonuclari_temizler_bos_sonuc_acik_ileti_verir()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = [Olay(1)] };
        var v = await Vm(f);
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Single(v.DegisiklikGecmisi);
        v.GecmisTur = v.GecmisTurleri.Single(t => t.Varlik == "Kanal");
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Empty(v.DegisiklikGecmisi);
        Assert.Equal(KasaKontrolViewModel.GecmisBosMetni, v.GecmisOzeti);
        Assert.False(v.GecmisDahaFazlaVar);
    }

    [Fact]
    public async Task Bitis_baslangictan_once_ise_istek_gitmez_ve_hata_yazilir()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte();
        var v = await Vm(f);
        v.GecmisBaslangic = new(2026, 12, 5);
        v.GecmisBitis = new(2026, 12, 1);
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Empty(f.GecmisIstekleri);
        Assert.Equal("Bitiş tarihi başlangıçtan önce olamaz.", v.Hata);
    }

    [Fact]
    public async Task Izleyici_gecmisi_goremez_ve_istek_gitmez()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = [Olay(1)] };
        var v = await Vm(f, Rol.Izleyici);
        Assert.False(v.EditorMu);
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        await v.GecmisDahaFazlaCommand.ExecuteAsync(null);
        Assert.Empty(f.GecmisIstekleri);
        Assert.Empty(v.DegisiklikGecmisi);
        Assert.Null(v.Hata);
    }

    [Fact]
    public async Task Hata_sayfa_hatasina_yazilir_ilk_sorguda_liste_bos_daha_fazlada_liste_korunur()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = Enumerable.Range(1, KasaKontrolViewModel.GecmisSayfaBoyu + 1).Select(i => Olay(i)).ToList() };
        var v = await Vm(f);
        f.GecmisHatasi = new HttpRequestException("kapalı");
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.False(string.IsNullOrWhiteSpace(v.Hata));
        Assert.Empty(v.DegisiklikGecmisi);
        Assert.Null(v.GecmisOzeti);

        f.GecmisHatasi = null;
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Equal(KasaKontrolViewModel.GecmisSayfaBoyu, v.DegisiklikGecmisi.Count);
        f.GecmisHatasi = new HttpRequestException("kapalı");
        await v.GecmisDahaFazlaCommand.ExecuteAsync(null);
        Assert.Equal(KasaKontrolViewModel.GecmisSayfaBoyu, v.DegisiklikGecmisi.Count);
        Assert.True(v.GecmisDahaFazlaVar);
        Assert.False(string.IsNullOrWhiteSpace(v.Hata));
    }

    [Fact]
    public async Task Kayit_turu_secenekleri_tumu_ile_baslar_turkce_etiketlidir_ve_tekrarsizdir()
    {
        var v = await Vm(new KasaKontrolVeAylikGiderTests.Sahte());
        Assert.Same(KayitTuruSecenegi.Tumu, v.GecmisTurleri[0]);
        Assert.Equal("Tümü", KayitTuruSecenegi.Tumu.Ad);
        Assert.Equal("Gider", v.GecmisTurleri.Single(t => t.Varlik == "Islem").Ad);
        Assert.Equal("Aylık gider şablonu", v.GecmisTurleri.Single(t => t.Varlik == "AylikGiderSablon").Ad);
        Assert.Equal(v.GecmisTurleri.Count, v.GecmisTurleri.Select(t => t.Varlik).Distinct().Count());
        Assert.Equal(v.GecmisTurleri.Count, v.GecmisTurleri.Select(t => t.Ad).Distinct().Count());
        Assert.Equal(["Alış", "Alış kalemi"], v.GecmisTurleri.Skip(1).Select(t => t.Ad).Where(a => a.StartsWith("Alış")).Take(2));
    }

    [Fact]
    public async Task Oturum_degisince_gecmis_ve_secimler_temizlenir()
    {
        var f = new KasaKontrolVeAylikGiderTests.Sahte { GecmisOlaylari = [Olay(1)] };
        var auth = Auth();
        var v = new KasaKontrolViewModel(f, auth);
        await v.YukleAsync();
        v.GecmisTur = v.GecmisTurleri.Single(t => t.Varlik == "Islem");
        await v.GecmisiGosterCommand.ExecuteAsync(null);
        Assert.Single(v.DegisiklikGecmisi);
        auth.OturumSurumu++;
        Assert.Empty(v.DegisiklikGecmisi);
        Assert.Null(v.GecmisOzeti);
        Assert.False(v.GecmisDahaFazlaVar);
    }

    [Fact]
    public void Bilinmeyen_kayit_turu_ve_olay_turu_oldugu_gibi_gosterilir()
    {
        var s = new KasaKontrolDegisiklikSatiri(Olay(5, "YeniVarlik", "YeniTur", "alici"), AktorGoster: true);
        Assert.EndsWith("YeniTur · YeniVarlik #5 · Alıcı #1", s.Baslik);
    }
}
