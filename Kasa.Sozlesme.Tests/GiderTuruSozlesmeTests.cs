using System.Net;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;
using GiderTuruListesi = Kasa.Core.GiderTuruListesi;

namespace Kasa.Sozlesme.Tests;

/// <summary>Gider türü (docs/specs/2026-12-02-gider-turleri.md) gerçek sunucuya karşı: işlemin türü yazılır ve okunur, listede türe göre süzülür,
/// yalnız türü değiştirilir ve ayın tür dağılımı istemci türlerine aynı alanlarla gelir.</summary>
public class GiderTuruSozlesmeTests : SozlesmeTemeli
{
    [Fact]
    [KosulluAlanSenaryosu(typeof(Kasa.Api.Servisler.IslemOkuDto), nameof(Kasa.Api.Servisler.IslemOkuDto.GiderTuru))]
    [SozlesmeKapsami(nameof(IKasaApi.IslemOlusturAsync), nameof(IKasaApi.IslemlerAsync), nameof(IIslemSayfalamaApi.IslemlerSayfasiAsync),
        nameof(IKasaApi.GiderTuruDegistirAsync), nameof(IKasaApi.GiderTurleriAsync))]
    public async Task Islem_turu_yazilir_suzulur_degistirilir_ve_tur_dagilimi_gelir()
    {
        var ct = TestContext.Current.CancellationToken;
        var o = await Editor();
        var pos = await o.Kasa.IslemOlusturAsync(new IslemYaz(Bugun, "Pos ücreti", 100m, "MEZAT", GiderTipi.Cari, null, GiderTuru: GiderTurleri.PosKomisyonu));
        var turSuz = await o.Kasa.IslemOlusturAsync(new IslemYaz(Bugun, "Kargo", 40m, "MEZAT", GiderTipi.Cari, null, GiderTuru: ""));
        Assert.Equal((GiderTurleri.PosKomisyonu, null), (pos.GiderTuru, turSuz.GiderTuru));

        var liste = await o.Kasa.IslemlerAsync(Bugun, Bugun);
        Assert.Equal(GiderTurleri.PosKomisyonu, liste.Single(i => i.Id == pos.Id).GiderTuru);
        Assert.Null(liste.Single(i => i.Id == turSuz.Id).GiderTuru);

        Assert.Equal(pos.Id, Assert.Single(await o.Kasa.IslemlerAsync(giderTuru: GiderTurleri.PosKomisyonu)).Id);
        Assert.Equal(turSuz.Id, Assert.Single(await o.Kasa.IslemlerAsync(giderTuru: GiderTurleri.BelirlenmemisSuzgeci)).Id);
        var sayfa = await o.Sayfalama.IslemlerSayfasiAsync(giderTuru: GiderTurleri.PosKomisyonu, ct: ct);
        Assert.Equal(pos.Id, Assert.Single(sayfa.Kayitlar).Id);

        var degisti = await o.Kasa.GiderTuruDegistirAsync(turSuz.Id, new GiderTuruYaz(GiderTurleri.KargoNakliye, turSuz.Surum), ct);
        Assert.Equal((turSuz.Id, GiderTurleri.KargoNakliye, 40m, turSuz.Surum + 1), (degisti.Id, degisti.GiderTuru, degisti.TutarTl, degisti.Surum));
        var eskiSurum = await Assert.ThrowsAsync<KasaApiException>(() => o.Kasa.GiderTuruDegistirAsync(turSuz.Id, new GiderTuruYaz(GiderTurleri.Fatura, turSuz.Surum), ct));
        Assert.Equal(HttpStatusCode.Conflict, eskiSurum.DurumKodu);

        var rapor = await o.Kasa.GiderTurleriAsync(Bugun.Year, Bugun.Month, ct);
        Assert.Equal((Bugun.Year, Bugun.Month), (rapor.Yil, rapor.Ay));
        var posSatiri = rapor.Satirlar.Single(s => s.Tur == GiderTurleri.PosKomisyonu);
        Assert.Equal((GiderTuruListesi.Ad(GiderTurleri.PosKomisyonu), 100m), (posSatiri.Ad, posSatiri.Toplam));
        Assert.Equal(100m, posSatiri.Kanallar.Single(k => k.Kanal == "MEZAT").Tutar);
        Assert.Equal(40m, rapor.Satirlar.Single(s => s.Tur == GiderTurleri.KargoNakliye).Toplam);
        Assert.Equal(0m, rapor.Pos.Toplam.BrutKartSatisi);
        Assert.Null(rapor.Pos.Toplam.Oran);
        Assert.Null(rapor.Uyari);
    }
}
