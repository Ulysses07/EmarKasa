using System.Net;
using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Krediler'de erken kapamayı geri alma (docs/specs/2026-12-05-kart-silme-geri-alma.md §4): etkin kapama taksiti varken
/// "Erken kapamayı geri al" açılır; sunucu önizlemesi kaç taksidin döneceğini söyler; gerekçe zorunludur; sunucu reddederse yeniden
/// deneme aynı istek kimliğini kullanır; pencere açıkken seçim değişirse geri alınmaz; izleyici geri alamaz.</summary>
public class KrediKapamaGeriAlmaTests
{
    private static KrediTakipDto KapamaliKredi(KrediTakipDto k, string durum = "Bekliyor")
        => k with { Taksitler = [.. k.Taksitler, new KrediPlanTaksitDto(k.Id * 10, 9, k.Taksitler[0].Tarih, 500, durum, "Erken kapama: Banka", k.KanalPaylari)] };

    private static async Task<(KrediTakipViewModel Vm, FinansTakipTests.Sahte Api)> Kur(Rol rol = Rol.Editor, int krediSayisi = 1, bool kapamali = true)
    {
        var api = new FinansTakipTests.Sahte();
        if (kapamali)
            api.Kredi = KapamaliKredi(api.Kredi);
        if (krediSayisi > 1)
            api.KrediListesi = Enumerable.Range(0, krediSayisi).Select(i => api.Kredi with { Id = api.Kredi.Id + i, Ad = $"Kredi {i + 1}" }).ToList();
        var finans = new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] };
        var vm = new KrediTakipViewModel(api, finans, new AuthViewModel(new SahteApi()) { AktifRol = rol });
        await vm.YukleAsync();
        await vm.SecCommand.ExecuteAsync(vm.Krediler[0]);
        return (vm, api);
    }

    private static Task GeriAl(KrediTakipViewModel vm, string gerekce, Action? pencereAcikken = null, bool bosGerekce = false)
    {
        var kredi = vm.Secili!;
        return vm.GerekceyleAsync(() => { pencereAcikken?.Invoke(); return Task.FromResult<string?>(gerekce); }, (g, o) => vm.KapamaGeriAlAsync(kredi, g, o), bosGerekce);
    }

    [Fact]
    public async Task Etkin_kapama_varken_geri_alma_acik_yokken_kapali()
    {
        var (vm, _) = await Kur();
        Assert.True(vm.KapamaGeriAlinabilir);
        Assert.True(vm.KapamaDugmeleriGorunur);

        var (yok, _) = await Kur(kapamali: false);
        Assert.False(yok.KapamaGeriAlinabilir);
    }

    [Fact]
    public async Task Kapama_formu_acikken_geri_alma_gizli_kapaninca_geri_gelir()
    {
        var (vm, _) = await Kur();
        Assert.True(vm.KapamaGeriAlinabilir);

        vm.KapamaAcCommand.Execute(null);
        Assert.False(vm.KapamaGeriAlinabilir);

        vm.KapamaKapatCommand.Execute(null);
        Assert.True(vm.KapamaGeriAlinabilir);
    }

    [Fact]
    public void Sifir_taksitte_uyari_geri_gelecek_taksit_olmadigini_soyler()
        => Assert.Equal("Kredi: Kapama taksiti silinir; geri gelecek iptal edilmiş taksit yok. Geri alma nedenini yazın.",
            KrediTakipViewModel.KapamaGeriAlmaUyarisi("Kredi", 0));

    [Fact]
    public void Uyari_metni_birebir()
        => Assert.Equal("Kredi: Kapama taksiti silinir ve iptal edilen 4 taksit geri gelir. Tarihi geçmiş olanlar kendi günlerinde kasaya işlenir. Geri alma nedenini yazın.",
            KrediTakipViewModel.KapamaGeriAlmaUyarisi("Kredi", 4));

    [Fact]
    public async Task Onizleme_sayiyi_verir_sunucu_reddederse_null_ve_hata()
    {
        var (vm, api) = await Kur();
        var onizleme = await vm.KapamaGeriAlmaOnizleAsync(vm.Secili!);
        Assert.Equal(3, onizleme!.GeriGelenSayisi);

        api.KapamaOnizlemeHatasi = new KasaApiException(HttpStatusCode.Conflict, "Bu kredinin geri alınacak erken kapaması yok.");
        Assert.Null(await vm.KapamaGeriAlmaOnizleAsync(vm.Secili!));
        Assert.Equal("Bu kredinin geri alınacak erken kapaması yok.", vm.Hata);
    }

    [Fact]
    public async Task Gerekceyle_geri_alinir_kredi_guncellenir_ileti_yazilir()
    {
        var (vm, api) = await Kur();
        var kredi = vm.Secili!;

        await GeriAl(vm, " Yanlış kapama ");

        var (id, govde) = Assert.Single(api.KapamaGeriAlmalari);
        Assert.Equal((kredi.Id, kredi.Surum, "Yanlış kapama"), (id, govde.Surum, govde.Aciklama));
        Assert.NotEqual(Guid.Empty, govde.IstekId);
        Assert.Equal("Erken kapama geri alındı; iptal edilen taksitler plana döndü.", vm.Mesaj);
        Assert.Null(vm.Hata);
    }

    [Fact]
    public async Task Gerekcesiz_istek_gitmez()
    {
        var (vm, api) = await Kur();
        await GeriAl(vm, "  ", bosGerekce: true);
        Assert.Empty(api.KapamaGeriAlmalari);
        Assert.Equal("Geri alma nedenini yazın.", vm.Hata);
    }

    [Fact]
    public async Task Sunucu_reddederse_yeniden_deneme_ayni_istek_kimligini_kullanir()
    {
        var (vm, api) = await Kur();
        api.KapamaGeriAlmaHatasi = new KasaApiException(HttpStatusCode.Conflict, "2026-08-31 tarihine kadar dönem kilitli.");
        await GeriAl(vm, "Yanlış kapama");
        Assert.Equal("2026-08-31 tarihine kadar dönem kilitli.", vm.Hata);

        api.KapamaGeriAlmaHatasi = null;
        await GeriAl(vm, "Yanlış kapama");
        Assert.Equal(2, api.KapamaGeriAlmalari.Count);
        Assert.Equal(api.KapamaGeriAlmalari[0].Govde.IstekId, api.KapamaGeriAlmalari[1].Govde.IstekId);
    }

    [Fact]
    public async Task Pencere_acikken_secim_degisirse_geri_alinmaz()
    {
        var (vm, api) = await Kur(krediSayisi: 2);
        Assert.Equal("Kredi 1", vm.Secili!.Ad);

        await GeriAl(vm, "Yanlış kapama", () => vm.SecCommand.Execute(vm.Krediler[1]));

        Assert.Empty(api.KapamaGeriAlmalari);
        Assert.Equal("Seçili kredi değişti. Geri almak istediğiniz krediyi yeniden seçip tekrar deneyin.", vm.Hata);
    }

    [Fact]
    public async Task Izleyici_geri_alamaz()
    {
        var (vm, api) = await Kur(Rol.Izleyici);
        await GeriAl(vm, "Yanlış kapama");
        Assert.Empty(api.KapamaGeriAlmalari);
    }
}
