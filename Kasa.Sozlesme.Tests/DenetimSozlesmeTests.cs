using Kasa.ApiClient;

namespace Kasa.Sozlesme.Tests;

/// <summary>İptal gerekçesi ve iptal anı (denetim izinden) istemci türlerine taşınır; değişiklik geçmişi (GET api/denetim) tarih, kayıt
/// türü ve sayfa süzgeçleriyle istemci türüne birebir okunur. Sunucu davranışını DenetimIziTests ayrıca kapsar.</summary>
public class DenetimSozlesmeTests : SozlesmeTemeli
{
    /// <summary>İptal edilen aylık gider ödemesi ay listesinin ayrı iptal listesinde, iptal edilen ekstre satırı belgenin kayıt
    /// listesinde gerekçesi ve iptal anıyla (denetim izinden) istemci türlerine taşınır; iptal edilen ödemenin planı yeniden
    /// 'Planlandi' olur.</summary>
    [Fact]
    [SozlesmeKapsami(nameof(IAylikGiderApi.AylikGiderlerAsync), nameof(IAylikGiderApi.AylikGiderIptalAsync), nameof(IEkstreAktarmaApi.EkstreKayitIptalAsync),
        nameof(IEkstreAktarmaApi.EkstreBelgeAsync))]
    public async Task Iptal_gerekcesi_ve_iptal_ani_aylik_gider_ve_ekstre_istemci_turlerine_tasinir()
    {
        var o = await Editor();
        await o.Kasa.AyarGuncelleAsync(new AyarYaz(Baslangic, 1000m));
        var sablon = await o.AylikGider.AylikGiderSablonKaydetAsync(null, new AylikGiderSablonYaz(Guid.NewGuid(), 0, "Kira", "Kira", 5000m, 5, "Genel", [], new DateOnly(Bugun.Year, Bugun.Month, 1)));
        var odenen = await o.AylikGider.AylikGiderOdeAsync(sablon.Id, new AylikGiderOdemeYaz(Guid.NewGuid(), sablon.Surum, Bugun.Year, Bugun.Month, Bugun, "Havale"));
        var iptal = await o.AylikGider.AylikGiderIptalAsync(odenen.OdemeId!.Value, new AylikGiderIptalYaz(Guid.NewGuid(), "Kira yanlış aya girildi"));
        Assert.Equal(("Iptal", "Kira yanlış aya girildi"), (iptal.Durum, iptal.IptalAciklamasi));
        Assert.NotNull(iptal.IptalZamani);
        var ay = await o.AylikGider.AylikGiderlerAsync(Bugun.Year, Bugun.Month);
        Assert.Equal(("Planlandi", 0m), (Assert.Single(ay.Kayitlar).Durum, ay.OdenenToplam));
        var iptalEdilen = Assert.Single(ay.Iptaller!);
        Assert.Equal((odenen.OdemeId, "Iptal", "Kira yanlış aya girildi", iptal.IptalZamani), (iptalEdilen.OdemeId, iptalEdilen.Durum, iptalEdilen.IptalAciklamasi, iptalEdilen.IptalZamani));

        var belge = await o.Ekstre.EkstreYukleAsync("%PDF-1.7 sozlesme"u8.ToArray(), "ekstre.pdf", "Banka", "Akbank", "Ana hesap", null, TestContext.Current.CancellationToken);
        var okunan = Assert.Single(belge.Satirlar);
        var istek = new EkstreKaydetYaz(Guid.NewGuid(), belge.Surum, [new EkstreSatirYaz(okunan.No, okunan.Tarih!.Value, okunan.Aciklama, Math.Abs(okunan.Tutar!.Value), "Gider", "Genel", [])]);
        var onizleme = await o.Ekstre.EkstreOnizlemeAsync(belge.Id, istek);
        belge = await o.Ekstre.EkstreKaydetAsync(belge.Id, istek with { OnizlemeOzeti = onizleme.OnizlemeOzeti, TekrarOnay = true });
        var kayit = Assert.Single(belge.Kayitlar);
        Assert.Equal(((string?)null, (DateTimeOffset?)null), (kayit.IptalAciklamasi, kayit.IptalZamani));
        await o.Ekstre.EkstreKayitIptalAsync(belge.Id, kayit.Id, new EkstreIptalYaz(Guid.NewGuid(), "Yanlış satır"));
        var satir = Assert.Single((await o.Ekstre.EkstreBelgeAsync(belge.Id)).Kayitlar);
        Assert.Equal((true, "Yanlış satır"), (satir.Iptal, satir.IptalAciklamasi));
        Assert.NotNull(satir.IptalZamani);
    }

    /// <summary>Gerçek sunucuda editörün değişiklik geçmişi: kayıt türü ve tarih süzgeci, iki sayfalık okuma ve izleyiciye kapalılık.</summary>
    [Fact]
    [SozlesmeKapsami(nameof(IKasaKontrolApi.DegisiklikGecmisiAsync), nameof(IKasaApi.IslemOlusturAsync), nameof(IKasaApi.IslemGuncelleAsync))]
    public async Task Degisiklik_gecmisi_tarih_ve_kayit_turu_suzgeciyle_sayfa_sayfa_istemci_turune_okunur()
    {
        var o = await Editor();
        await o.Kasa.AyarGuncelleAsync(new AyarYaz(Baslangic, 1000m));
        var gider = await o.Kasa.IslemOlusturAsync(new IslemYaz(Bugun, "Geçmiş", 10m, "MEZAT", GiderTipi.Cari, null));
        await o.Kasa.IslemGuncelleAsync(gider.Id, new IslemYaz(Bugun, "Geçmiş", 20m, "MEZAT", GiderTipi.Cari, null));

        var tumu = await o.Kontrol.DegisiklikGecmisiAsync(Bugun, Bugun, "Islem");
        Assert.Equal(["Degistir", "Ekle"], tumu.Select(x => x.Tur));
        Assert.All(tumu, x => Assert.Equal((gider.Id.ToString(), "editor"), (x.VarlikId, x.AktorRol)));
        Assert.Contains("Tutar", tumu[0].YeniJson);
        var ilk = await o.Kontrol.DegisiklikGecmisiAsync(Bugun, Bugun, "Islem", adet: 1);
        var ikinci = await o.Kontrol.DegisiklikGecmisiAsync(Bugun, Bugun, "Islem", oncekiId: ilk[^1].Id, adet: 1);
        Assert.Equal(tumu.Select(x => x.Id), ilk.Concat(ikinci).Select(x => x.Id));
        Assert.Empty(await o.Kontrol.DegisiklikGecmisiAsync(Bugun.AddDays(1), varlik: "Islem"));
        Assert.Empty(await o.Kontrol.DegisiklikGecmisiAsync(bitis: Bugun.AddDays(-1), varlik: "Islem"));
        var hata = await Assert.ThrowsAsync<KasaApiException>(() => o.Kontrol.DegisiklikGecmisiAsync(Bugun, Bugun.AddDays(-1)));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, hata.DurumKodu);
    }
}
