using Kasa.ApiClient;

namespace Kasa.Sozlesme.Tests;

/// <summary>Web POS (docs/specs/2026-12-01-webpos-komisyon-orani.md): gelirin web POS kısmı yazılır ve okunur, ayın dayanağı
/// (kanal başına tutar ve toplam) gerçek sunucudan istemciye aynı alanlarla gelir.</summary>
public class WebPosSozlesmeTests : SozlesmeTemeli
{
    [Fact]
    [SozlesmeKapsami(nameof(IKasaApi.AyarlarAsync), nameof(IKasaApi.AyarGuncelleAsync), nameof(IKasaApi.GelenKaydetAsync), nameof(IKasaApi.GelenlerAsync), nameof(IKasaApi.WebPosAyAsync))]
    public async Task Gelirin_web_pos_kismi_yazilir_okunur_ve_ayin_dayanagi_gelir()
    {
        var o = await Editor();
        var ayar = await o.Kasa.AyarlarAsync();
        await o.Kasa.AyarGuncelleAsync(new AyarYaz(Baslangic, ayar.KasaAcilisDevri, ayar.Surum));

        var gelen = await o.Kasa.GelenKaydetAsync(new GelenYaz(Baslangic, "MEZAT", 1200m, WebPosTutarTl: 1000m));

        Assert.Equal((1200m, 1000m), (gelen.TutarTl, gelen.WebPosTutarTl));
        Assert.Equal(1000m, Assert.Single(await o.Kasa.GelenlerAsync(Baslangic)).WebPosTutarTl);
        var ay = await o.Kasa.WebPosAyAsync(Baslangic.Year, Baslangic.Month);
        Assert.Equal((Baslangic.Year, Baslangic.Month, 1000m), (ay.Yil, ay.Ay, ay.Toplam));
        var kanal = Assert.Single(ay.Kanallar);
        Assert.Equal(("MEZAT", 1000m), (kanal.Kanal, kanal.WebPosTutarTl));
        Assert.True(ay.DonemSayisi >= ay.GirilenDonem && ay.GirilenDonem >= 1);
    }
}
