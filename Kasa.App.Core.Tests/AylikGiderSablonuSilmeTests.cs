using System.ComponentModel;
using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Aylık giderlerde şablon silme (docs/specs/2026-11-30-aylik-gider-sablonu-silme.md): düzenlenen şablon gerekçeyle silinir,
/// listeden kalkar, form kapanır ve ay yeniden yüklenir (planlanan satırı kalkar); gerekçesiz istek gitmez; sunucu reddederse (kayıtlı
/// ödeme, kilitli ay) ileti şablon formunda görünür, şablon kalır ve yeniden deneme aynı istek kimliğini kullanır; izleyici silemez;
/// gerekçe penceresi açıkken düzenlenen şablon değişirse uyarıda adı geçmeyen şablon silinmez.</summary>
public class AylikGiderSablonuSilmeTests
{
    private static AylikGiderSablonDto Sablon(int id, string ad) => new(id, 2, ad, "Kira", 100m, 5, "Genel", [], new DateOnly(2026, 9, 1), true);

    private static async Task<(AylikGiderViewModel Vm, KasaKontrolVeAylikGiderTests.Sahte Api)> Kur(Rol rol = Rol.Editor)
    {
        var api = new KasaKontrolVeAylikGiderTests.Sahte { SablonListesi = [Sablon(1, "Kira"), Sablon(2, "Elektrik")] };
        var finans = new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] };
        var vm = new AylikGiderViewModel(api, finans, new AuthViewModel(new SahteApi()) { AktifRol = rol });
        await vm.YukleAsync();
        await vm.SablonSecAsync(vm.Sablonlar.Single(s => s.Veri.Id == 1));
        return (vm, api);
    }

    /// <summary>Sayfanın akışı: şablon pencere açılmadan yakalanır, onaydan sonra o şablonla silme istenir.</summary>
    private static Task Sil(AylikGiderViewModel vm, string gerekce, Action? pencereAcikken = null, bool bosGerekce = false)
    {
        var sablon = vm.DuzenlenenSablon!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.SablonSilAsync(sablon, g, o), bosGerekce);
    }

    [Fact]
    public async Task Duzenlenen_sablon_gerekceyle_silinir_listeden_kalkar_form_kapanir_ay_yenilenir()
    {
        var (vm, api) = await Kur();
        Assert.True(vm.SablonFormuAcik);
        Assert.Equal("Kira", Assert.Single(vm.Kayitlar).Veri.Ad);

        await Sil(vm, " Yanlış şablon girildi ");

        var (id, govde) = Assert.Single(api.SablonSilmeleri);
        Assert.Equal((1, 2, "Yanlış şablon girildi"), (id, govde.Surum, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.Equal(["Elektrik"], vm.Sablonlar.Select(s => s.Veri.Ad));
        Assert.False(vm.SablonFormuAcik);
        Assert.Null(vm.DuzenlenenSablon);
        Assert.Equal("Yeni aylık gider şablonu", vm.SablonBasligi);
        Assert.Empty(vm.Kayitlar);
        Assert.True(vm.VeriHazir);
        Assert.Equal("Şablon silindi; planlanan aylık gider kalktı.", vm.Mesaj);
        Assert.Null(vm.Hata);
        Assert.False(vm.SablonHatalari.Var);
    }

    [Fact]
    public async Task Gerekcesiz_silme_istegi_gitmez()
    {
        var (vm, api) = await Kur();
        await Sil(vm, "  ", bosGerekce: true);
        Assert.Empty(api.SablonSilmeleri);
        Assert.Equal("Silme nedenini yazın.", vm.SablonHatalari.Genel);
        Assert.Equal(2, vm.Sablonlar.Count);
        Assert.True(vm.SablonFormuAcik);
    }

    [Fact]
    public async Task Sunucu_reddederse_ileti_sablon_formunda_sablon_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        const string ileti = "Bu şablonun kaydedilmiş ödemeleri var: 09.2026. Şablonu silmeden önce bu ödemeleri \"Ödemeyi iptal et\" ile iptal edin.";
        api.SablonSilmeHatasi = new KasaApiException(HttpStatusCode.Conflict, ileti);
        var gosterIstegi = 0;
        vm.SablonHatalari.GosterIstendi += (_, _) => gosterIstegi++;

        await Sil(vm, "Yanlış giriş");

        Assert.Equal(ileti, vm.SablonHatalari.Genel);
        Assert.True(gosterIstegi > 0);
        Assert.Equal(2, vm.Sablonlar.Count);
        Assert.True(vm.SablonFormuAcik);
        Assert.Equal(1, vm.DuzenlenenSablon!.Id);
        Assert.Null(vm.Mesaj);

        api.SablonSilmeHatasi = null;
        await Sil(vm, "Yanlış giriş");
        Assert.Equal(2, api.SablonSilmeleri.Count);
        Assert.Equal(api.SablonSilmeleri[0].Girdi.IstekId, api.SablonSilmeleri[1].Girdi.IstekId);
        Assert.Single(vm.Sablonlar);
        Assert.False(vm.SablonHatalari.Var);
    }

    [Fact]
    public async Task Gerekce_penceresi_acikken_duzenlenen_sablon_degisirse_silinmez()
    {
        var (vm, api) = await Kur();

        await Sil(vm, "Yanlış giriş", () => vm.SablonSec(vm.Sablonlar.Single(s => s.Veri.Id == 2)));

        Assert.Empty(api.SablonSilmeleri);
        Assert.Equal("Elektrik", vm.DuzenlenenSablon!.Ad);
        Assert.Equal(2, vm.Sablonlar.Count);
        Assert.Equal("Düzenlenen şablon değişti. Silmek istediğiniz şablonu yeniden açıp tekrar deneyin.", vm.SablonHatalari.Genel);
    }

    [Fact]
    public async Task Izleyici_sablonu_silemez()
    {
        var (vm, api) = await Kur(Rol.Izleyici);
        Assert.Null(vm.DuzenlenenSablon);
        await vm.SablonSilAsync(api.SablonListesi[0], "Yanlış giriş", vm.OturumNesli);
        Assert.Empty(api.SablonSilmeleri);
        Assert.Equal(2, vm.Sablonlar.Count);
    }

    /// <summary>Sayfanın "Şablonu sil" düğmesi düzenlenen şablona bağlıdır: yalnız var olan şablon düzenlenirken doludur, yeni
    /// şablonda boştur; her değişimi bildirilir.</summary>
    [Fact]
    public async Task Duzenlenen_sablon_yalniz_var_olan_sablonda_dolu_ve_degisimi_bildirilir()
    {
        var (vm, _) = await Kur();
        var bildirimler = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => bildirimler.Add(e.PropertyName);
        Assert.Equal(1, vm.DuzenlenenSablon!.Id);

        await vm.YeniCommand.ExecuteAsync(null);
        Assert.Null(vm.DuzenlenenSablon);
        Assert.Contains(nameof(vm.DuzenlenenSablon), bildirimler);

        bildirimler.Clear();
        await vm.SablonSecAsync(vm.Sablonlar.Single(s => s.Veri.Id == 2));
        Assert.Equal(2, vm.DuzenlenenSablon!.Id);
        Assert.Contains(nameof(vm.DuzenlenenSablon), bildirimler);
    }
}
