using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>AY-02: ay kilidi düğmeleri durumdan bağımsız değil; kilit durumuna ve seçili aya göre yalnız uygulanabilir olan görünür.</summary>
public class AyKilidiDugmeleriTests
{
    private static async Task<AyKilidiViewModel> Hazirla(DateOnly? kilit, int yil, int ay)
    {
        var vm = new AyKilidiViewModel(new Sahte(kilit), new AuthViewModel(new SahteApi()) { AktifRol = Rol.Editor });
        await vm.YukleAsync();
        vm.SeciliAy(yil, ay);
        return vm;
    }

    [Fact]
    public async Task Kilit_yokken_yalniz_kapat_gorunur()
    {
        var vm = await Hazirla(null, 2026, 9);
        Assert.True(vm.KapatGorunur);
        Assert.False(vm.AcGorunur);
    }

    [Theory]
    [InlineData(9, true, true)]    // seçili ay kilidin sonrası (ay sonu 30.09 > 31.08): kapatılabilir; açılacak kilit seçili aydan önce
    [InlineData(8, false, true)]   // seçili ay kilitli (ay sonu = kilit tarihi): kapat anlamsız, aç uygulanır
    [InlineData(7, false, true)]   // daha eski kilitli ay
    public async Task Kilit_varken_secili_aya_gore_uygulanabilir_dugme_gorunur(int ay, bool kapat, bool ac)
    {
        var vm = await Hazirla(new DateOnly(2026, 8, 31), 2026, ay);
        Assert.Equal(kapat, vm.KapatGorunur);
        Assert.Equal(ac && ay <= 8, vm.AcGorunur);
        if (ay == 9)
            Assert.False(vm.AcGorunur);
    }

    [Fact]
    public async Task Ay_degisince_dugmeler_yenilenir()
    {
        var vm = await Hazirla(new DateOnly(2026, 8, 31), 2026, 8);
        var degisen = new List<string?>();
        vm.PropertyChanged += (_, e) => degisen.Add(e.PropertyName);
        vm.SeciliAy(2026, 10);
        Assert.Contains(nameof(vm.KapatGorunur), degisen);
        Assert.Contains(nameof(vm.AcGorunur), degisen);
        Assert.True(vm.KapatGorunur);
        Assert.False(vm.AcGorunur);
    }

    private sealed class Sahte(DateOnly? kilit) : IAylikGiderApi
    {
        public Task<AyKilidiDto> AyKilidiAsync() => Task.FromResult(new AyKilidiDto(1, kilit, []));
        public Task<IReadOnlyList<AylikGiderSablonDto>> AylikGiderSablonlariAsync() => throw new NotSupportedException();
        public Task<AylikGiderSablonDto> AylikGiderSablonKaydetAsync(int? id, AylikGiderSablonYaz girdi) => throw new NotSupportedException();
        public Task AylikGiderSablonSilAsync(int id, AylikGiderSablonSilYaz girdi) => throw new NotSupportedException();
        public Task<AylikGiderAyDto> AylikGiderlerAsync(int yil, int ay) => throw new NotSupportedException();
        public Task<AylikGiderSatirDto> AylikGiderOdeAsync(int sablonId, AylikGiderOdemeYaz girdi) => throw new NotSupportedException();
        public Task<AylikGiderSatirDto> AylikGiderIptalAsync(int odemeId, AylikGiderIptalYaz girdi) => throw new NotSupportedException();
        public Task<AyKilidiDto> AyKilidiDegistirAsync(bool kapat, AyKilidiYaz girdi) => throw new NotSupportedException();
    }
}
