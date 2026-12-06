using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>BL-01: bildirim satırının eylemi Windows bildirimine tıklamayla aynı yoldan ilgili kaydı açar ve bildirimi okundu yapar;
/// "Tümünü okundu işaretle" okunmamışların hepsini işaretler.</summary>
public class BildirimSatirEylemiTests
{
    private static BildirimDto B(int id, string hedef, bool okundu = false) => new(id, "Başlık", "Mesaj", new(2026, 12, 1), okundu, hedef, "SonOdeme", 1);

    private static async Task<(BildirimViewModel Vm, Sahte Api)> Hazirla(params BildirimDto[] liste)
    {
        var api = new Sahte(liste);
        var auth = new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor };
        var vm = new BildirimViewModel(api, auth, new BildirimOrtami(api, auth).Nobetci);
        await vm.YukleAsync();
        return (vm, api);
    }

    [Theory]
    [InlineData("/#cards/3", "//kartlar?KartId=3", "Kartı göster")]
    [InlineData("/#loans/7", "//krediler?KrediId=7", "Krediyi göster")]
    [InlineData("/#cheques/5", "//cekler?CekId=5", "Çeki göster")]
    public async Task Satir_eylemi_ilgili_kaydin_rotasini_doner_ve_okundu_isaretler(string hedef, string rota, string metin)
    {
        var (vm, api) = await Hazirla(B(11, hedef));
        Assert.Equal(metin, vm.Bildirimler[0].EylemMetni);
        Assert.Equal(rota, await vm.AcAsync(vm.Bildirimler[0]));
        Assert.Equal([11], api.Okunanlar);
        Assert.True(vm.Bildirimler[0].Veri.Okundu);
    }

    [Fact]
    public async Task Okunmus_bildirimde_eylem_yine_rotayi_doner_ama_tekrar_okundu_gondermez()
    {
        var (vm, api) = await Hazirla(B(11, "/#cheques/5", okundu: true));
        Assert.Equal("//cekler?CekId=5", await vm.AcAsync(vm.Bildirimler[0]));
        Assert.Empty(api.Okunanlar);
    }

    [Fact]
    public async Task Taninmayan_hedefte_rota_donmez_yalniz_okundu_isaretlenir()
    {
        var (vm, api) = await Hazirla(B(12, "/#home"));
        Assert.Equal("Okundu işaretle", vm.Bildirimler[0].EylemMetni);
        Assert.True(vm.Bildirimler[0].EylemGorunur);
        Assert.Null(await vm.AcAsync(vm.Bildirimler[0]));
        Assert.Equal([12], api.Okunanlar);
    }

    [Fact]
    public async Task Okunmus_ve_tanimsiz_hedefli_satirda_eylem_gizlenir()
    {
        var (vm, _) = await Hazirla(B(12, "/#home", okundu: true), B(13, "/#cards/1", okundu: true));
        Assert.False(vm.Bildirimler[0].EylemGorunur);
        Assert.True(vm.Bildirimler[1].EylemGorunur);
    }

    [Fact]
    public async Task Tumunu_okundu_isaretle_yalniz_okunmamislari_gonderir()
    {
        var (vm, api) = await Hazirla(B(1, "/#cards/1"), B(2, "/#loans/2", okundu: true), B(3, "/#cheques/3"));
        Assert.True(vm.OkunmamisVar);
        await vm.TumunuOkunduCommand.ExecuteAsync(null);
        Assert.Equal([1, 3], api.Okunanlar);
        Assert.All(vm.Bildirimler, s => Assert.True(s.Veri.Okundu));
        Assert.False(vm.OkunmamisVar);
    }

    private sealed class Sahte(IReadOnlyList<BildirimDto> liste) : IBildirimApi
    {
        public List<int> Okunanlar { get; } = [];
        public Task<IReadOnlyList<BildirimDto>> BildirimlerAsync() => Task.FromResult(liste);
        public Task<BildirimAyarDto> BildirimAyarlariAsync() => Task.FromResult(new BildirimAyarDto(true, 9, 0, "Europe/Istanbul", 3));
        public Task<BildirimAyarDto> BildirimAyarKaydetAsync(BildirimAyarYaz g) => Task.FromResult(new BildirimAyarDto(g.Etkin, g.Saat, g.Dakika, "Europe/Istanbul", 4));
        public Task BildirimOkunduAsync(int id) { Okunanlar.Add(id); return Task.CompletedTask; }
        public Task<PushAnahtarDto> BildirimAnahtariAsync() => Task.FromResult(new PushAnahtarDto(true, "public"));
        public Task<IReadOnlyList<BildirimCihaziDto>> BildirimCihazlariAsync() => Task.FromResult<IReadOnlyList<BildirimCihaziDto>>([]);
        public Task BildirimCihaziKaldirAsync(int id) => Task.CompletedTask;
    }
}
