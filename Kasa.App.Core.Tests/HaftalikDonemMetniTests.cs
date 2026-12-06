using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>HF-02 / YB-01: Haftalık satırında dönem tek satırdır ("3–9 Ağustos"); yıl yalnız içinde bulunulan yıldan farklıysa ya da dönem
/// iki yıla yayılıyorsa yazılır. Ekran okuyucu adı dönemi ve sonucu söyler. Tarihler ve tutarlar uydurmadır.</summary>
public class HaftalikDonemMetniTests
{
    private static HaftalikSatir Satir(DateOnly bas, DateOnly bit, int simdikiYil, decimal sonuc = 0m, decimal dagilim = 0m)
        => new(new HaftalikOzetDto(new DonemDto(bas, bit, bas.Year, bas.Month), [], 0m, 0m, sonuc, 0m, dagilim), simdikiYil);

    [Fact]
    public void Ayni_ayda_tek_satir_gun_araligi_ve_ay_adi_yil_yok()
        => Assert.Equal("3–9 Ağustos", Satir(new(2026, 8, 3), new(2026, 8, 9), 2026).DonemMetni);

    [Fact]
    public void Yil_simdikinden_farkliysa_sona_eklenir()
        => Assert.Equal("3–9 Ağustos 2025", Satir(new(2025, 8, 3), new(2025, 8, 9), 2026).DonemMetni);

    [Fact]
    public void Iki_ayi_kapsayan_donem_iki_ay_adi_yazar()
        => Assert.Equal("29 Haziran – 5 Temmuz", Satir(new(2026, 6, 29), new(2026, 7, 5), 2026).DonemMetni);

    [Fact]
    public void Iki_yila_yayilan_donem_her_iki_yili_yazar_simdiki_yil_ne_olursa_olsun()
    {
        Assert.Equal("29 Aralık 2025 – 4 Ocak 2026", Satir(new(2025, 12, 29), new(2026, 1, 4), 2026).DonemMetni);
        Assert.Equal("29 Aralık 2025 – 4 Ocak 2026", Satir(new(2025, 12, 29), new(2026, 1, 4), 2025).DonemMetni);
    }

    [Fact]
    public void Tek_gunluk_parca_aralik_degil_gun_yazar()
        => Assert.Equal("31 Ağustos", Satir(new(2026, 8, 31), new(2026, 8, 31), 2026).DonemMetni);

    [Fact]
    public void Erisilebilir_ad_donemi_ve_sonucu_soyler()
        => Assert.Equal("3–9 Ağustos, kasa sonucu -1.234,50 ₺", Satir(new(2026, 8, 3), new(2026, 8, 9), 2026, sonuc: -1234.5m).ErisilebilirAd);

    [Fact]
    public void Erisilebilir_ad_dagilim_bekleyen_tutari_da_soyler()
        => Assert.Equal("3–9 Ağustos, kasa sonucu 100,00 ₺, Dağılım bekleyen: 25,00 ₺", Satir(new(2026, 8, 3), new(2026, 8, 9), 2026, 100m, 25m).ErisilebilirAd);

    [Fact]
    public async Task Gorunum_modeli_satirlara_icinde_bulunulan_yili_verir()
    {
        var api = new SahteApi();
        api.HaftalikListe = [new HaftalikOzetDto(new DonemDto(new(2026, 8, 3), new(2026, 8, 9), 2026, 8), [], 0m, 0m, 0m, 0m)];
        var vm = new HaftalikViewModel(api, zaman: new IslemEditorTests.SabitZaman(new DateOnly(2027, 1, 5)));

        await vm.YukleAsync();

        Assert.Equal("3–9 Ağustos 2026", Assert.Single(vm.Donemler).DonemMetni);
    }
}
