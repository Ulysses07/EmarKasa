using Kasa.Core.Kodlar;

namespace Kasa.Core.Tests;

/// <summary>Gider türü listesi (docs/specs/2026-12-02-gider-turleri.md "Tür listesi") ve kaynaktan gelen türler.</summary>
public class GiderTurleriTests
{
    [Fact]
    public void Liste_spec_tablosuyla_ayni()
    {
        Assert.Equal(11, GiderTuruListesi.Secilebilir.Count);
        Assert.Equal(14, GiderTuruListesi.Tumu.Count);
        Assert.Equal("POS komisyonu (BSMV dahil)", GiderTuruListesi.Ad(GiderTurleri.PosKomisyonu));
        Assert.Equal("Faturalar (elektrik, su, telefon, internet)", GiderTuruListesi.Ad(GiderTurleri.Fatura));
        Assert.Equal("Türü belirlenmemiş", GiderTuruListesi.Ad(null));
        Assert.Equal("Bilinmeyen", GiderTuruListesi.Ad("Bilinmeyen"));
        Assert.False(GiderTuruListesi.SecilebilirMi(GiderTurleri.KartOdemesi));
        Assert.True(GiderTuruListesi.SecilebilirMi(GiderTurleri.Diger));
        Assert.False(GiderTuruListesi.SecilebilirMi(null));
        Assert.Equal("Belirlenmemis", GiderTurleri.BelirlenmemisSuzgeci);
        Assert.Equal(GiderTuruListesi.Secilebilir, GiderTuruListesi.Tumu.Take(11));
        Assert.All(GiderTuruListesi.Tumu, k => Assert.Equal(k, k.ToString()));
    }

    [Fact]
    public void Cek_gider_satirlari_kaynaktan_tur_alir()
    {
        var donemler = DonemUretici.Uret(new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 31));
        var cek = new CekBilgisi(9, CekTurleri.Cek, CekYonleri.Verilen, "100", "Deneme Kisi", 10_000m);
        var hareketler = new[]
        {
            new CekHareketi(1, 1, CekHareketTurleri.Odeme, new(2026, 9, 10), 1_000m, Kanal: "MEZAT"),
            new CekHareketi(2, 2, CekHareketTurleri.Ciro, new(2026, 9, 11), 2_000m, Kanal: "MEZAT", Karsi: "Tedarik A"),
            new CekHareketi(3, 3, CekHareketTurleri.Donus, new(2026, 9, 12), 2_000m, Kanal: "MEZAT"),
            new CekHareketi(4, 4, CekHareketTurleri.Kirdirma, new(2026, 9, 13), 3_000m, NetTutar: 2_900m, Kanal: "MEZAT", Karsi: "Banka A"),
        };
        var (_, islemler) = CekTuretici.Satirlar(cek, hareketler, donemler);
        Assert.Equal(
            new[] { GiderTurleri.CekOdemesi, GiderTurleri.Tedarikci, GiderTurleri.Tedarikci, GiderTurleri.KrediMasrafi },
            islemler.Select(i => i.GiderTuru));
    }

    [Fact]
    public void Kredi_taksit_giderleri_kredi_taksidi_turunde()
    {
        var kredi = new Kredi("Deneme kredi", 12_000m, new DateOnly(2026, 8, 3), 3, 4_100m, 15, "MEZAT");
        var taksitler = KrediTuretici.TaksitGiderleri(kredi);
        Assert.Equal(3, taksitler.Count);
        Assert.All(taksitler, t => Assert.Equal(GiderTurleri.KrediTaksidi, t.GiderTuru));
    }
}
