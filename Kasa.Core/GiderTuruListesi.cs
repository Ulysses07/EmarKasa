using Kasa.Core.Kodlar;
using static Kasa.Core.Kodlar.GiderTurleri;

namespace Kasa.Core;

/// <summary>Gider türü listeleri ve görünen adları (docs/specs/2026-12-02-gider-turleri.md "Tür listesi"); kodlar
/// <see cref="GiderTurleri"/>'ndedir. Ad, spec tablosundaki görünen adı tek yerde tutar.</summary>
public static class GiderTuruListesi
{
    /// <summary>Kullanıcının seçebildiği türler (spec tablosu sırası).</summary>
    public static IReadOnlyList<string> Secilebilir { get; } =
        [Tedarikci, PosKomisyonu, BankaMasrafi, KrediMasrafi, KiraAidat, VergiSgk, Maas, KargoNakliye, Fatura, OrtakOdemesi, Diger];

    /// <summary>Tüm türler: seçilebilirler ve yalnız kaynağından gelenler.</summary>
    public static IReadOnlyList<string> Tumu { get; } = [.. Secilebilir, KartOdemesi, KrediTaksidi, CekOdemesi];

    public static string Ad(string? kod) => kod switch
    {
        null => "Türü belirlenmemiş",
        Tedarikci => "Tedarikçi ödemesi",
        PosKomisyonu => "POS komisyonu (BSMV dahil)",
        BankaMasrafi => "Banka masrafı ve EFT ücreti",
        KrediMasrafi => "Kredi faizi ve masrafı",
        KiraAidat => "Kira ve aidat",
        VergiSgk => "Vergi ve SGK",
        Maas => "Maaş",
        KargoNakliye => "Kargo ve nakliye",
        Fatura => "Faturalar (elektrik, su, telefon, internet)",
        OrtakOdemesi => "Ortaklara ödeme",
        Diger => "Diğer",
        KartOdemesi => "Kredi kartı ödemesi",
        KrediTaksidi => "Kredi taksidi",
        CekOdemesi => "Çek ödemesi",
        _ => kod,
    };

    public static bool SecilebilirMi(string? kod) => kod is not null && Secilebilir.Contains(kod);
}
