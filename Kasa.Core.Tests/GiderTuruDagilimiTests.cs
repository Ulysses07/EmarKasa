using Kasa.Core.Kodlar;

namespace Kasa.Core.Tests;

/// <summary>Aylık gider türü dağılımı (docs/specs/2026-12-02-gider-turleri.md "API", "Aylık tür dağılımı"). Tür yalnız sınıflandırmadır:
/// dağılım <see cref="HesapMotoru.AylikHesapla"/>'nın gider sütunlarını türlere böler. Her testte değişmezler aynı girdilerle aylık raporla
/// karşılaştırılır (<see cref="Dagilim"/>).</summary>
public class GiderTuruDagilimiTests
{
    private static readonly Kanal[] IkiKanal = [new("MEZAT"), new("TOPTAN")];
    private static readonly Kanal[] UcKanal = [new("MEZAT"), new("PERAKENDE"), new("TOPTAN")];
    private static readonly IReadOnlyList<Donem> Donemler = DonemUretici.Uret(new DateOnly(2026, 4, 1), new DateOnly(2027, 2, 28));

    private static DateOnly Mayis(int gun) => new(2026, 5, gun);
    private static DateOnly Haziran(int gun) => new(2026, 6, gun);
    private static DateOnly Temmuz(int gun) => new(2026, 7, gun);

    private static Islem G(DateOnly tarih, decimal tutar, string kanal, GiderTipi tip, string? tur, bool bekliyor = false, bool genel = false) =>
        new(tarih, "Deneme cari", tutar, kanal, tip, DagilimBekliyor: bekliyor, YalnizGenelKasa: genel) { GiderTuru = tur };

    private static GiderTuruKanalTutari K(string kanal, decimal tutar) => new(kanal, tutar);

    /// <summary>Dağılımı hesaplar ve değişmezleri aynı girdilerle aylık raporla karşılaştırır: her kanalın satır toplamı = CariGiden +
    /// SabitGider + KrediKarti, Ortak toplamı = ortak gider (aktif kanallarda Σ OrtakPay), Genel = GenelGider, DagilimBekleyen =
    /// DagilimBekleyenTutar; her satırda kanallar verilen sırayla, Toplam = hücrelerin toplamı, Ad listedeki ad.</summary>
    private static GiderTuruDagilimi Dagilim(int yil, int ay, IReadOnlyList<Kanal> kanallar, IReadOnlyList<Islem> islemler)
    {
        var dagilim = HesapMotoru.GiderTurleriHesapla(yil, ay, kanallar, islemler);
        var rapor = HesapMotoru.AylikHesapla(yil, ay, kanallar, islemler, [], Donemler);
        Assert.Equal((yil, ay), (dagilim.Yil, dagilim.Ay));
        for (var j = 0; j < kanallar.Count; j++)
        {
            var kanal = rapor.Kanallar[j];
            Assert.All(dagilim.Satirlar, s => Assert.Equal(kanallar[j].Ad, s.Kanallar[j].Kanal));
            Assert.Equal(kanal.CariGiden + kanal.SabitGider + kanal.KrediKarti, dagilim.Satirlar.Sum(s => s.Kanallar[j].Tutar));
        }
        Assert.All(dagilim.Satirlar, s => Assert.Equal(kanallar.Count, s.Kanallar.Count));
        Assert.Equal(rapor.Kanallar.Sum(k => k.OrtakPay), dagilim.Satirlar.Sum(s => s.Ortak));
        Assert.Equal(rapor.GenelGider, dagilim.Satirlar.Sum(s => s.Genel));
        Assert.Equal(rapor.DagilimBekleyenTutar, dagilim.Satirlar.Sum(s => s.DagilimBekleyen));
        Assert.All(dagilim.Satirlar, s => Assert.Equal(s.Kanallar.Sum(k => k.Tutar) + s.Ortak + s.Genel + s.DagilimBekleyen, s.Toplam));
        Assert.All(dagilim.Satirlar, s => Assert.Equal(GiderTuruListesi.Ad(s.Tur), s.Ad));
        return dagilim;
    }

    [Fact]
    public void Kanal_tur_toplamlari_aylik_raporla_ayni()
    {
        var islemler = new[]
        {
            G(Haziran(3), 1_000m, "MEZAT", GiderTipi.Cari, GiderTurleri.Tedarikci),
            G(Haziran(4), 250m, "MEZAT", GiderTipi.Cari, GiderTurleri.Tedarikci),
            G(Haziran(5), 80m, "MEZAT", GiderTipi.SabitGider, GiderTurleri.PosKomisyonu),
            G(Haziran(6), 2_400m, "TOPTAN", GiderTipi.SabitGider, GiderTurleri.Maas),
            G(Haziran(7), 35.50m, "TOPTAN", GiderTipi.Cari, GiderTurleri.BankaMasrafi),
            G(Haziran(8), 60m, "TOPTAN", GiderTipi.Cari, null),
            // Mayıs'ın K.K'sı Haziran'ın sonucuna girer; Haziran'ın K.K'sı Temmuz'a, Temmuz'un kaydı kendi ayına.
            G(Mayis(20), 400m, "TOPTAN", GiderTipi.KrediKarti, GiderTurleri.Tedarikci),
            G(Haziran(20), 999m, "MEZAT", GiderTipi.KrediKarti, GiderTurleri.Tedarikci),
            G(Temmuz(2), 777m, "MEZAT", GiderTipi.Cari, GiderTurleri.Tedarikci),
        };

        var dagilim = Dagilim(2026, 6, IkiKanal, islemler);

        Assert.Equal(new string?[] { GiderTurleri.Tedarikci, GiderTurleri.PosKomisyonu, GiderTurleri.BankaMasrafi, GiderTurleri.Maas, null },
            dagilim.Satirlar.Select(s => s.Tur));
        var tedarikci = dagilim.Satirlar[0];
        Assert.Equal([K("MEZAT", 1_250m), K("TOPTAN", 400m)], tedarikci.Kanallar);
        Assert.Equal(1_650m, tedarikci.Toplam);
        Assert.Equal([K("MEZAT", 80m), K("TOPTAN", 0m)], dagilim.Satirlar[1].Kanallar);
        Assert.Equal([K("MEZAT", 0m), K("TOPTAN", 35.50m)], dagilim.Satirlar[2].Kanallar);
        Assert.Equal([K("MEZAT", 0m), K("TOPTAN", 2_400m)], dagilim.Satirlar[3].Kanallar);
        Assert.All(dagilim.Satirlar, s => Assert.Equal((0m, 0m, 0m), (s.Ortak, s.Genel, s.DagilimBekleyen)));
    }

    [Fact]
    public void Ortak_giderin_turu_ortak_sutununda_kanal_toplamlari_raporla_ayni()
    {
        var islemler = new[]
        {
            G(Haziran(6), 300m, KanalEtiketleri.Ortak, GiderTipi.SabitGider, GiderTurleri.KiraAidat),
            // Kanallara tam bölünmeyen kuruş: dağılımda paylara bölünmez, Ortak sütununda tek tutar.
            G(Haziran(9), 100.01m, KanalEtiketleri.Ortak, GiderTipi.Cari, GiderTurleri.Fatura),
            G(Haziran(3), 50m, "PERAKENDE", GiderTipi.Cari, GiderTurleri.Fatura),
        };

        var dagilim = Dagilim(2026, 6, UcKanal, islemler);

        Assert.Equal(new string?[] { GiderTurleri.KiraAidat, GiderTurleri.Fatura }, dagilim.Satirlar.Select(s => s.Tur));
        var kira = dagilim.Satirlar[0];
        Assert.Equal([K("MEZAT", 0m), K("PERAKENDE", 0m), K("TOPTAN", 0m)], kira.Kanallar);
        Assert.Equal((300m, 300m), (kira.Ortak, kira.Toplam));
        var fatura = dagilim.Satirlar[1];
        Assert.Equal([K("MEZAT", 0m), K("PERAKENDE", 50m), K("TOPTAN", 0m)], fatura.Kanallar);
        Assert.Equal((100.01m, 150.01m), (fatura.Ortak, fatura.Toplam));
    }

    [Fact]
    public void Kartla_odenen_giderin_turu_etki_ayinda_gorunur()
    {
        var islemler = new[]
        {
            G(Mayis(20), 400m, "MEZAT", GiderTipi.KrediKarti, GiderTurleri.KargoNakliye),
            G(Mayis(22), 30m, "MEZAT", GiderTipi.Cari, GiderTurleri.KargoNakliye),
            // Aralık'ın K.K'sı ertesi yılın Ocak'ına girer.
            G(new DateOnly(2026, 12, 15), 70m, "TOPTAN", GiderTipi.KrediKarti, GiderTurleri.Tedarikci),
        };

        var mayis = Dagilim(2026, 5, IkiKanal, islemler);
        var haziran = Dagilim(2026, 6, IkiKanal, islemler);

        Assert.Equal([K("MEZAT", 30m), K("TOPTAN", 0m)], Assert.Single(mayis.Satirlar).Kanallar);
        var kargo = Assert.Single(haziran.Satirlar);
        Assert.Equal(GiderTurleri.KargoNakliye, kargo.Tur);
        Assert.Equal([K("MEZAT", 400m), K("TOPTAN", 0m)], kargo.Kanallar);
        Assert.Empty(Dagilim(2026, 12, IkiKanal, islemler).Satirlar);
        Assert.Equal([K("MEZAT", 0m), K("TOPTAN", 70m)], Assert.Single(Dagilim(2027, 1, IkiKanal, islemler).Satirlar).Kanallar);
    }

    [Fact]
    public void Turu_olmayan_satir_belirlenmemis_satirinda_en_sonda()
    {
        var islemler = new[]
        {
            G(Haziran(2), 70m, "MEZAT", GiderTipi.Cari, null),
            G(Haziran(3), 30m, "TOPTAN", GiderTipi.SabitGider, null),
            G(Haziran(4), 10m, "MEZAT", GiderTipi.Cari, GiderTurleri.CekOdemesi),
            G(Haziran(5), 20m, "MEZAT", GiderTipi.Cari, GiderTurleri.Diger),
            // Listede olmayan (eski) kod uydurulmaz ve kaybolmaz: kodunun adıyla, türsüz satırdan önce.
            G(Haziran(6), 5m, "MEZAT", GiderTipi.Cari, "EskiKod"),
            // Toplamı sıfır olan tür satır vermez.
            G(Haziran(7), 40m, "TOPTAN", GiderTipi.Cari, GiderTurleri.OrtakOdemesi),
            G(Haziran(8), -40m, "TOPTAN", GiderTipi.Cari, GiderTurleri.OrtakOdemesi),
        };

        var dagilim = Dagilim(2026, 6, IkiKanal, islemler);

        Assert.Equal(new string?[] { GiderTurleri.Diger, GiderTurleri.CekOdemesi, "EskiKod", null }, dagilim.Satirlar.Select(s => s.Tur));
        var belirsiz = dagilim.Satirlar[^1];
        Assert.Equal("Türü belirlenmemiş", belirsiz.Ad);
        Assert.Equal([K("MEZAT", 70m), K("TOPTAN", 30m)], belirsiz.Kanallar);
        Assert.Equal(100m, belirsiz.Toplam);
        Assert.Equal("EskiKod", dagilim.Satirlar[2].Ad);
    }

    [Fact]
    public void Genel_ve_dagilim_bekleyen_ayri_sutunda()
    {
        var islemler = new[]
        {
            G(Haziran(3), 8m, KanalEtiketleri.GenelKasa, GiderTipi.Cari, GiderTurleri.BankaMasrafi, genel: true),
            G(Haziran(5), 120m, "MEZAT", GiderTipi.Cari, GiderTurleri.BankaMasrafi),
            G(Haziran(4), 500m, KanalEtiketleri.DagilimBekliyor, GiderTipi.Cari, GiderTurleri.Tedarikci, bekliyor: true),
            // Dağılım bekleyen K.K de etki ayında (Haziran) dağılım bekleyen sütununda.
            G(Mayis(25), 60m, KanalEtiketleri.DagilimBekliyor, GiderTipi.KrediKarti, GiderTurleri.Tedarikci, bekliyor: true),
            G(Haziran(9), 15m, KanalEtiketleri.GenelKasa, GiderTipi.SabitGider, null, genel: true),
        };

        var dagilim = Dagilim(2026, 6, IkiKanal, islemler);

        Assert.Equal(new string?[] { GiderTurleri.Tedarikci, GiderTurleri.BankaMasrafi, null }, dagilim.Satirlar.Select(s => s.Tur));
        var tedarikci = dagilim.Satirlar[0];
        Assert.Equal([K("MEZAT", 0m), K("TOPTAN", 0m)], tedarikci.Kanallar);
        Assert.Equal((0m, 0m, 560m, 560m), (tedarikci.Ortak, tedarikci.Genel, tedarikci.DagilimBekleyen, tedarikci.Toplam));
        var banka = dagilim.Satirlar[1];
        Assert.Equal([K("MEZAT", 120m), K("TOPTAN", 0m)], banka.Kanallar);
        Assert.Equal((0m, 8m, 0m, 128m), (banka.Ortak, banka.Genel, banka.DagilimBekleyen, banka.Toplam));
        Assert.Equal((15m, 15m), (dagilim.Satirlar[2].Genel, dagilim.Satirlar[2].Toplam));
    }
}
