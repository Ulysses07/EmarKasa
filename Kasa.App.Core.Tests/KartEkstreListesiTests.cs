using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Kartlar ekranı UX düzeltmeleri: ekstre sırası (D7, açık ekstreler son ödemeye göre, gecikmiş üstte), ödeme formunun
/// ekstre seçicisi ve "kalan borç · doldur" (D8), tutar ile ₺ arasında bölünmez boşluk (KR-05).</summary>
public class KartEkstreListesiTests
{
    private static readonly DateOnly Bugun = new(2026, 10, 10);

    // Id, kesim, son ödeme, borç, ödenen, kalan.
    private static KartEkstreDto E(int id, DateOnly kesim, DateOnly sonOdeme, decimal borc, decimal odenen)
        => new(id, kesim, sonOdeme, borc, odenen, borc - odenen, null);

    private static readonly KartEkstreDto[] Ekstreler =
    [
        E(1, new(2026, 8, 1), new(2026, 8, 11), 100, 100),    // kapalı, eski
        E(2, new(2026, 9, 1), new(2026, 9, 11), 300, 100),    // açık, son ödemesi geçmiş (gecikmiş), kalan 200
        E(3, new(2026, 10, 1), new(2026, 10, 21), 500, 0),    // açık, kalan 500
        E(4, new(2026, 9, 15), new(2026, 9, 25), 50, 50),     // kapalı, ağustostan yeni
    ];

    private static async Task<(KartTakipViewModel Vm, FinansTakipTests.Sahte Api)> Kur(params KartEkstreDto[] ekstreler)
    {
        var api = new FinansTakipTests.Sahte();
        api.Kart = api.Kart with { Ekstreler = ekstreler.Length == 0 ? Ekstreler : ekstreler };
        var vm = new KartTakipViewModel(api, new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] },
            new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor }, zaman: new IslemEditorTests.SabitZaman(Bugun));
        await vm.YukleAsync();
        await vm.KutuSecCommand.ExecuteAsync(vm.Kartlar[0]);
        vm.FormAcCommand.Execute(KartFormu.Odeme);
        return (vm, api);
    }

    // ---- D7: ekstre sırası ----

    [Fact]
    public async Task Acik_ekstreler_son_odemeye_gore_artan_ustte_kapalilar_yeniden_eskiye_altta()
    {
        var (vm, _) = await Kur();

        Assert.Equal([2, 3, 4, 1], vm.Ekstreler.Select(e => e.Veri.Id));
    }

    [Fact]
    public async Task Son_odemesi_gecmis_acik_ekstre_gecikti_sayilir_kapali_ya_da_vadesi_gelmemis_sayilmaz()
    {
        var (vm, _) = await Kur();

        Assert.Equal([true, false, false, false], vm.Ekstreler.Select(e => e.Gecikti));
        Assert.EndsWith("Gecikti", vm.Ekstreler[0].Baslik);
        Assert.DoesNotContain("Gecikti", vm.Ekstreler[1].Baslik);
        // Son ödeme günü bugünse henüz geçmedi (KartTakipSatiri.SonOdemeGecti ile aynı kural).
        Assert.False(new EkstreSatiri(E(9, new(2026, 9, 30), Bugun, 10, 0), new IslemEditorTests.SabitZaman(Bugun)).Gecikti);
    }

    // ---- D8: ödeme formunun ekstre seçicisi ----

    [Fact]
    public async Task Ekstre_seciminin_ilk_secenegi_en_eski_acik_ekstreler_ve_varsayilan_secilidir()
    {
        var (vm, _) = await Kur();

        Assert.Equal("En eski açık ekstreler (önerilen)", vm.OdemeEkstreSecenekleri[0].Ad);
        Assert.Null(vm.OdemeEkstreSecenekleri[0].Ekstre);
        Assert.Equal(vm.Ekstreler.Select(e => e.Veri.Id), vm.OdemeEkstreSecenekleri.Skip(1).Select(s => s.Ekstre!.Veri.Id));
        Assert.Same(vm.OdemeEkstreSecenekleri[0], vm.OdemeSecimi);
        Assert.Null(vm.OdemeEkstresi);
    }

    [Fact]
    public async Task Ilk_secenek_eski_dagit_dugmesi_gibi_ekstreyi_bosaltir_digeri_ekstreyi_secer()
    {
        var (vm, _) = await Kur();

        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[2];
        Assert.Same(vm.Ekstreler[1], vm.OdemeEkstresi);

        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[0];
        Assert.Null(vm.OdemeEkstresi);
    }

    [Fact]
    public async Task Varsayilan_secimle_odeme_ekstresiz_gider_secili_ekstreyle_o_ekstreye_gider()
    {
        var (vm, api) = await Kur();
        vm.OdemeTutari = 40m;
        await vm.OdemeOnizleCommand.ExecuteAsync(null);
        await vm.OdemeKaydetCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(api.OdemeIstekleri).EkstreId);

        vm.FormAcCommand.Execute(KartFormu.Odeme);
        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[2];
        vm.OdemeTutari = 30m;
        await vm.OdemeOnizleCommand.ExecuteAsync(null);
        await vm.OdemeKaydetCommand.ExecuteAsync(null);
        Assert.Equal(3, api.OdemeIstekleri[1].EkstreId);
    }

    [Fact]
    public async Task Secenek_ekstre_secimi_degisince_onizleme_kalkar()
    {
        var (vm, _) = await Kur();
        vm.OdemeTutari = 40m;
        await vm.OdemeOnizleCommand.ExecuteAsync(null);
        Assert.True(vm.OdemeOnizlemeGuncel);

        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[1];

        Assert.False(vm.OdemeOnizlemeGuncel);
    }

    [Fact]
    public async Task Liste_yenilenince_secim_korunur_kart_yeniden_secilince_en_eskiye_doner()
    {
        var (vm, _) = await Kur();
        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[2];

        await vm.YukleAsync();
        Assert.Equal(3, vm.OdemeSecimi!.Ekstre!.Veri.Id);
        Assert.Equal(3, vm.OdemeEkstresi!.Veri.Id);

        vm.Sec(vm.Kartlar[0]);
        Assert.Same(vm.OdemeEkstreSecenekleri[0], vm.OdemeSecimi);
        Assert.Null(vm.OdemeEkstresi);
    }

    // ---- D8: kalan borç · doldur ----

    [Fact]
    public async Task Kalan_borc_varsayilanda_acik_ekstrelerin_toplami_secili_ekstrede_onun_kalanidir()
    {
        var (vm, _) = await Kur();

        Assert.Equal(700m, vm.OdemeKalanBorc);
        Assert.True(vm.OdemeKalanVar);
        Assert.Equal("Kalan borç 700,00\u00A0₺", vm.OdemeKalanMetni);

        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[1];
        Assert.Equal(200m, vm.OdemeKalanBorc);

        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[3];   // kapalı ekstre: kalan 0
        Assert.Equal(0m, vm.OdemeKalanBorc);
        Assert.False(vm.OdemeKalanVar);
    }

    [Fact]
    public async Task Doldur_tutari_secimin_kalan_borcuna_esitler_ve_onizlemeyi_eskitir()
    {
        var (vm, _) = await Kur();
        vm.OdemeTutari = 40m;
        await vm.OdemeOnizleCommand.ExecuteAsync(null);

        vm.OdemeKalaniDoldurCommand.Execute(null);
        Assert.Equal(700m, vm.OdemeTutari);
        Assert.False(vm.OdemeOnizlemeGuncel);

        vm.OdemeSecimi = vm.OdemeEkstreSecenekleri[2];
        vm.OdemeKalaniDoldurCommand.Execute(null);
        Assert.Equal(500m, vm.OdemeTutari);
    }

    [Fact]
    public async Task Acik_ekstre_yoksa_doldur_calismaz()
    {
        var (vm, _) = await Kur(E(1, new(2026, 8, 1), new(2026, 8, 11), 100, 100));
        vm.OdemeTutari = 12m;

        Assert.False(vm.OdemeKalaniDoldurCommand.CanExecute(null));
        Assert.False(vm.OdemeKalanVar);
    }

    // ---- KR-05 ----

    [Fact]
    public void Tl_simgeli_tutar_ile_simge_arasinda_bolunmez_bosluk_koyar()
        => Assert.Equal("1.234,50\u00A0₺", Bicim.TlSimgeli(1234.5m));
}
