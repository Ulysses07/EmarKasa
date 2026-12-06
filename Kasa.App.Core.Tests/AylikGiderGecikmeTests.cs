using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>AG-04: planlanan tarihi geçmiş, ödenmemiş aylık gider "N gün gecikti" yazar; ötesi değişmez.</summary>
public class AylikGiderGecikmeTests
{
    private static AylikGiderSatirDto Dto(string durum, DateOnly tarih) => new(1, 1, "Kira", "Kira", 100, tarih, "Genel", [], durum, durum == "Odendi" ? 2 : null);

    [Theory]
    [InlineData("Planlandi", 8, "Kira · 7 gün gecikti", true)]       // bugün 8'i, plan 1'i
    [InlineData("Planlandi", 1, "Kira · Ödeme bekliyor", false)]     // plan bugün: gecikmedi
    [InlineData("Planlandi", 0, "Kira · Ödeme bekliyor", false)]     // plan henüz gelmedi
    [InlineData("Odendi", 8, "Kira · Ödendi", false)]                // ödenmiş gecikmez
    [InlineData("Iptal", 8, "Kira · Ödeme bekliyor", false)]         // iptal gecikmiş sayılmaz
    public void Gecikme_yalniz_planlanan_tarihi_gecmis_odenmemis_satirda_yazilir(string durum, int bugunGunu, string baslik, bool gecikti)
    {
        // bugun == 0: plan 8'i, bugün 1'i (plan gelecekte)
        var plan = bugunGunu == 0 ? new DateOnly(2026, 12, 8) : new DateOnly(2026, 12, 1);
        var bugun = bugunGunu == 0 ? new DateOnly(2026, 12, 1) : new DateOnly(2026, 12, bugunGunu);
        var satir = new AylikGiderSatiri(Dto(durum, plan), bugun);
        Assert.Equal(baslik, satir.Baslik);
        Assert.Equal(gecikti, satir.Gecikti);
    }

    [Fact]
    public void Saat_verilmezse_gecikme_gosterilmez()
    {
        var satir = new AylikGiderSatiri(Dto("Planlandi", new DateOnly(2020, 1, 1)));
        Assert.False(satir.Gecikti);
        Assert.Equal("Kira · Ödeme bekliyor", satir.Baslik);
    }

    [Fact]
    public async Task Ekran_modeli_satirlara_kendi_saatini_verir_ve_gecikenleri_sayar()
    {
        var saat = new ElleSaat(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
        var f = new KasaKontrolVeAylikGiderTests.Sahte();
        var vm = new AylikGiderViewModel(f, new SahteApi(), new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor }, saat) { AyTarihi = new DateTime(2026, 12, 1) };
        await vm.YukleAsync();
        Assert.Equal("Kira · 7 gün gecikti", vm.Kayitlar[0].Baslik);
        Assert.Equal(1, vm.GecikenSayisi);
        Assert.Equal("1 ödeme gecikti.", vm.GecikmeMetni);
    }
}
