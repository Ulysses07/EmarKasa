using System.Net;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.Sozlesme.Tests;

/// <summary>Haftanın ayrıntısı (docs/specs/2026-12-03-haftanin-ayrintisi.md) gerçek sunucuya karşı: geçmiş, içinde bulunulan ve gelecek hafta
/// istemci türlerine aynı alanlarla gelir; sınır dışı tarih okunur iletili 400 verir. Sözleşme sunucusunun "bugün"ü 25 Eylül 2026 cuma
/// (<see cref="SozlesmeFabrikasi.Bugun"/>); tutarlar ve adlar uydurmadır.</summary>
public class HaftaAyrintisiSozlesmeTests : SozlesmeTemeli
{
    [Fact]
    [SozlesmeKapsami(nameof(IKasaApi.HaftaAyrintisiAsync))]
    public async Task Gecmis_bu_ve_gelecek_hafta_istemci_turlerine_uyar_sinir_disi_400_verir()
    {
        var ct = TestContext.Current.CancellationToken;
        var o = await Editor();
        await o.Kasa.AyarGuncelleAsync(new AyarYaz(Baslangic, 1000m));
        var gecmisGun = new DateOnly(2026, 9, 9);      // 7–13 Eylül (geçmiş)
        var buHaftaGun = new DateOnly(2026, 9, 22);    // 21–27 Eylül (bugünün haftası)
        var gelecekGun = new DateOnly(2026, 10, 1);    // 28 Eylül–4 Ekim; dönem ay sonunda kesilir: 28–30 Eylül, 1–4 Ekim
        await o.Kasa.IslemOlusturAsync(new IslemYaz(gecmisGun, "Geçmiş nakliye", 120m, "MEZAT", GiderTipi.Cari, null, GiderTuru: GiderTurleri.KargoNakliye));
        await o.Kasa.IslemOlusturAsync(new IslemYaz(buHaftaGun, "Bu hafta gideri", 75.5m, "MEZAT", GiderTipi.Cari, null));
        await o.Kasa.IslemOlusturAsync(new IslemYaz(gelecekGun, "İleri tarihli kira", 300m, "MEZAT", GiderTipi.SabitGider, null));

        var gecmis = await o.Kasa.HaftaAyrintisiAsync(gecmisGun, ct);
        Assert.Equal((new DateOnly(2026, 9, 7), new DateOnly(2026, 9, 13), HaftaDurumlari.Gecmis), (gecmis.Baslangic, gecmis.Bitis, gecmis.Durum));
        Assert.NotNull(gecmis.Ozet);
        Assert.Null(gecmis.Tahmin);
        Assert.Empty(gecmis.Odenecekler);
        var nakliye = Assert.Single(gecmis.Odenenler);
        Assert.Equal(("Geçmiş nakliye", GiderTurleri.KargoNakliye, 120m, gecmisGun), (nakliye.Aciklama, nakliye.GiderTuru, nakliye.Toplam, nakliye.Tarih));
        Assert.Equal(120m, nakliye.Kanallar.Single(k => k.Kanal == "MEZAT").Tutar);
        Assert.Equal(gecmis.Kanallar.Count, nakliye.Kanallar.Count);
        Assert.Equal(120m, gecmis.Toplamlar.Odenen.Single(k => k.Kanal == "MEZAT").Tutar);

        var bu = await o.Kasa.HaftaAyrintisiAsync(buHaftaGun, ct);
        Assert.Equal((new DateOnly(2026, 9, 21), new DateOnly(2026, 9, 27), HaftaDurumlari.BuHafta), (bu.Baslangic, bu.Bitis, bu.Durum));
        Assert.NotNull(bu.Ozet);
        Assert.NotNull(bu.Tahmin);
        Assert.Equal(75.5m, Assert.Single(bu.Odenenler).Toplam);
        Assert.Null(bu.Uyari);

        var gelecek = await o.Kasa.HaftaAyrintisiAsync(gelecekGun, ct);
        Assert.Equal(HaftaDurumlari.Gelecek, gelecek.Durum);
        Assert.Null(gelecek.Ozet);
        Assert.Null(gelecek.Tahmin);
        Assert.Empty(gelecek.Odenenler);
        var kira = Assert.Single(gelecek.Odenecekler);
        Assert.Equal(("İleri tarihli kira", HaftaOdenecekTurleri.IleriTarihliGider, 300m, gelecekGun), (kira.Aciklama, kira.Kaynak, kira.Toplam, kira.Tarih));
        Assert.False(kira.Gecikmis);

        var ileri = await Assert.ThrowsAsync<KasaApiException>(() => o.Kasa.HaftaAyrintisiAsync(Bugun.AddDays(57), ct));
        Assert.Equal(HttpStatusCode.BadRequest, ileri.DurumKodu);
        var once = await Assert.ThrowsAsync<KasaApiException>(() => o.Kasa.HaftaAyrintisiAsync(Baslangic.AddDays(-1), ct));
        Assert.Equal(HttpStatusCode.BadRequest, once.DurumKodu);
        Assert.Contains("takip başlangıcından önce", once.Message);
    }
}
