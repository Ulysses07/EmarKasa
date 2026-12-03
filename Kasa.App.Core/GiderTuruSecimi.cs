using Kasa.ApiClient;
using Kasa.Core.Kodlar;
// Kasa.Core'un kök ad alanı alınmaz (GiderTipi Kasa.ApiClient ile çakışır, CS0104); yalnız liste türü adlandırılır.
using GiderTuruListesi = Kasa.Core.GiderTuruListesi;

namespace Kasa.App.Core;

/// <summary>Gider türü seçim satırı: <paramref name="Kod"/> sunucuya gider (boş dize = "Türü belirlenmemiş", yazmada türü temizler),
/// <paramref name="Ad"/> ekranda görünür.</summary>
public sealed record GiderTuruSecenegi(string Kod, string Ad);

/// <summary>Listedeki kaydın türünü değiştirme eylemi: satır ve seçilen tür (komut tek parametre alır).</summary>
public sealed record GiderTuruDegisimi(IslemDto Satir, GiderTuruSecenegi Secenek);

/// <summary>Gider türü seçenekleri ve görünen adları (docs/specs/2026-12-02-gider-turleri.md "Masaüstü / iOS"): adlar Kasa.Core'daki tek listeden gelir,
/// masaüstü ve web aynı listeyi gösterir. Tür yalnız sınıflandırmadır; hiçbir tutarı değiştirmez.</summary>
public static class GiderTuruSecimi
{
    /// <summary>"Türü belirlenmemiş" (boş kod).</summary>
    public static GiderTuruSecenegi Belirlenmemis { get; } = new("", GiderTuruListesi.Ad(null));

    /// <summary>Form ve satır seçimi: önce "Türü belirlenmemiş", sonra kullanıcının seçebildiği türler spec tablosu sırasıyla.</summary>
    public static IReadOnlyList<GiderTuruSecenegi> Secenekler { get; } =
        [Belirlenmemis, .. GiderTuruListesi.Secilebilir.Select(kod => new GiderTuruSecenegi(kod, GiderTuruListesi.Ad(kod)))];

    /// <summary>Liste süzgeci: tüm türler (boş kod, süzülmez), türü belirlenmemişler, sonra kaynağından gelenler dahil bütün türler.</summary>
    public static IReadOnlyList<GiderTuruSecenegi> FiltreSecenekleri { get; } =
    [
        new("", "Tüm türler"),
        new(GiderTurleri.BelirlenmemisSuzgeci, GiderTuruListesi.Ad(null)),
        .. GiderTuruListesi.Tumu.Select(kod => new GiderTuruSecenegi(kod, GiderTuruListesi.Ad(kod))),
    ];

    public static string Ad(string? kod) => GiderTuruListesi.Ad(string.IsNullOrEmpty(kod) ? null : kod);

    /// <summary>Kullanıcının seçebildiği bir tür mü (kaynağından gelen tür ve boş kod değildir).</summary>
    public static bool SecilebilirMi(string? kod) => GiderTuruListesi.SecilebilirMi(kod);

    /// <summary>Kayıtlı türün seçeneği; boşsa "Türü belirlenmemiş". Kaynağından gelen tür seçilebilir listede olmadığından kendi adıyla ayrıca döner.</summary>
    public static GiderTuruSecenegi Bul(string? kod)
        => string.IsNullOrEmpty(kod) ? Belirlenmemis : Secenekler.FirstOrDefault(s => s.Kod == kod) ?? new(kod, Ad(kod));

    /// <summary>Önerinin dayanağı kısa yazı ("kural", "hafıza", "yapay zekâ", "ekstre açıklaması"); dayanak yoksa ya da bilinmiyorsa boş.</summary>
    public static string KaynakMetni(string? kaynak) => kaynak switch
    {
        GiderTuruKaynaklari.Kural => "kural",
        GiderTuruKaynaklari.Hafiza => "hafıza",
        GiderTuruKaynaklari.YapayZeka => "yapay zekâ",
        GiderTuruKaynaklari.Aciklama => "ekstre açıklaması",
        _ => "",
    };

    /// <summary>Kural formunda tür seçimi yalnız gider kuralında görünür (sunucu da başka kuralda dolu türü reddeder).</summary>
    public static bool KuralTuruSecilir(string? islemTuru) => islemTuru == EkstreIslemTurleri.Gider;

    /// <summary>Kural gövdesine yazılacak tür: gider kuralında seçim (seçilmediyse boş dize: tür yok), başka kuralda null (alan gönderilmez).</summary>
    public static string? KuralTuru(string? islemTuru, GiderTuruSecenegi? secim) => KuralTuruSecilir(islemTuru) ? secim?.Kod ?? "" : null;
}
