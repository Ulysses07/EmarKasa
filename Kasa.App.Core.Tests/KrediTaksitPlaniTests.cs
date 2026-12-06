using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core.Tests;

/// <summary>Kredi taksit planı (KD-01 / D9): işlenmiş taksitler tek "İşlenen N taksit" satırında katlıdır ve tıklanınca açılır;
/// işlenmemiş taksitler hep listededir; sıradaki (tarihi en yakın bekleyen) taksit vurgulanır. KD-02: ayrıntı kartının başlığı
/// seçili kredinin adıdır.</summary>
public class KrediTaksitPlaniTests
{
    private static readonly IReadOnlyList<TakipKanalPayi> Pay = [new(1, "MEZAT", 10)];

    private static KrediPlanTaksitDto T(int id, int no, int ay, string durum)
        => new(id, no, new DateOnly(2026, ay, 5), 10, durum, null, Pay);

    private static KrediTakipDto Kredi(params KrediPlanTaksitDto[] taksitler)
        => new(2, 3, "İşletme kredisi (Ziraat)", true, true, new DateOnly(2026, 1, 5), 100, new DateOnly(2026, 1, 5), 50, Pay, taksitler);

    private static async Task<KrediTakipViewModel> Kur(KrediTakipDto kredi)
    {
        var api = new FinansTakipTests.Sahte { Kredi = kredi };
        var vm = new KrediTakipViewModel(api, new SahteApi { KanallarListe = [new KanalDto(1, "MEZAT", true, 0, 0)] },
            new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor });
        await vm.YukleAsync();
        await vm.SecCommand.ExecuteAsync(vm.Krediler[0]);
        return vm;
    }

    private static readonly KrediPlanTaksitDto[] Plan =
    [
        T(11, 1, 1, TaksitDurumlari.KasayaIslendi),
        T(12, 2, 2, TaksitDurumlari.KasayaIslendi),
        T(13, 3, 3, TaksitDurumlari.KasayaIslendi),
        T(14, 4, 4, TaksitDurumlari.Bekliyor),
        T(15, 5, 5, TaksitDurumlari.Bekliyor),
        T(16, 6, 6, TaksitDurumlari.Iptal),
    ];

    [Fact]
    public async Task Islenenler_varsayilanda_katlidir_islenmemisler_listelenir()
    {
        var vm = await Kur(Kredi(Plan));

        Assert.True(vm.IslenenVar);
        Assert.False(vm.IslenenAcik);
        Assert.Equal(3, vm.IslenenSayisi);
        Assert.Equal("İşlenen 3 taksit", vm.IslenenBasligi);
        Assert.Equal([14, 15, 16], vm.GorunenTaksitler.Select(t => t.Veri.Id));
        // Tam liste (düzenleme ve testler için) değişmez.
        Assert.Equal(6, vm.Taksitler.Count);
    }

    [Fact]
    public async Task Islenen_satiri_acilir_kapanir_acikken_islenenler_planin_basinda_listelenir()
    {
        var vm = await Kur(Kredi(Plan));

        vm.IslenenleriGosterCommand.Execute(null);
        Assert.True(vm.IslenenAcik);
        Assert.Equal([11, 12, 13, 14, 15, 16], vm.GorunenTaksitler.Select(t => t.Veri.Id));

        vm.IslenenleriGosterCommand.Execute(null);
        Assert.False(vm.IslenenAcik);
        Assert.Equal([14, 15, 16], vm.GorunenTaksitler.Select(t => t.Veri.Id));
    }

    [Fact]
    public async Task Islenen_yoksa_satir_gorunmez_tum_taksitler_listelenir()
    {
        var vm = await Kur(Kredi(T(14, 1, 4, TaksitDurumlari.Bekliyor), T(15, 2, 5, TaksitDurumlari.Bekliyor)));

        Assert.False(vm.IslenenVar);
        Assert.Equal([14, 15], vm.GorunenTaksitler.Select(t => t.Veri.Id));
    }

    [Fact]
    public async Task Siradaki_taksit_tarihi_en_yakin_bekleyen_taksittir_iptal_ve_islenen_sayilmaz()
    {
        var vm = await Kur(Kredi(Plan));
        Assert.Equal(14, vm.SiradakiTaksitId);

        var bitmis = await Kur(Kredi(T(11, 1, 1, TaksitDurumlari.KasayaIslendi), T(16, 2, 2, TaksitDurumlari.Iptal)));
        Assert.Null(bitmis.SiradakiTaksitId);
    }

    [Fact]
    public async Task Baska_kredi_acilinca_ya_da_kredi_kaydedilince_katlanma_durumu_yenilenir()
    {
        var vm = await Kur(Kredi(Plan));
        vm.IslenenleriGosterCommand.Execute(null);

        // Aynı kredinin güncellenen planı (örn. taksit kaydı): açık durum korunur, işlenen sayısı ve sıradaki yenilenir.
        var guncel = Kredi(T(11, 1, 1, TaksitDurumlari.KasayaIslendi), T(12, 2, 2, TaksitDurumlari.KasayaIslendi), T(13, 3, 3, TaksitDurumlari.KasayaIslendi),
            T(14, 4, 4, TaksitDurumlari.KasayaIslendi), T(15, 5, 5, TaksitDurumlari.Bekliyor));
        vm.PlanYansit(guncel);
        Assert.True(vm.IslenenAcik);
        Assert.Equal("İşlenen 4 taksit", vm.IslenenBasligi);
        Assert.Equal(15, vm.SiradakiTaksitId);

        // Kredi yeniden açılınca (listeden seçim) plan yine katlı başlar.
        await vm.SecCommand.ExecuteAsync(vm.Krediler[0]);
        Assert.False(vm.IslenenAcik);
    }

    [Fact]
    public async Task Ayrinti_karti_basligi_secili_kredinin_adidir()
    {
        var vm = await Kur(Kredi(Plan));
        Assert.Equal("İşletme kredisi (Ziraat)", vm.KrediAyrintiBasligi);

        vm.YeniCommand.Execute(null);   // seçim kalkınca ad boş kalmaz
        Assert.Equal("Kredi ayrıntısı", vm.KrediAyrintiBasligi);
    }
}
