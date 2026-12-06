using System.Globalization;
using System.Runtime.CompilerServices;
using Kasa.Api.Data;
using Kasa.Core;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api;

/// <summary>
/// Haftalık kanal gelirinin web POS kısmından türeyen ay özeti (docs/specs/2026-12-01-webpos-komisyon-orani.md, kural 1 ve 3): ekstredeki
/// web POS komisyonunun kanallara oranlı bölünmesinin dayanağı. Oranın ayı satırın tarihinin takvim ayıdır; haftalık dönemler ay
/// sonunda kesildiği için her gelir satırı tek aya aittir.
/// </summary>
internal static class WebPosOranlari
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    // İstek (DbContext ömrü) başına ay özeti: ekstre satırlarının doğrulaması, önizlemesi ve kaydı aynı ayı satır satır yeniden hesaplamaz.
    // Haftalık gelirler ekstre isteğinin içinde değişmez (istekler arası değişiklik yeni DbContext ile görülür).
    private static readonly ConditionalWeakTable<KasaDbContext, Dictionary<(int Yil, int Ay), WebPosAyDto>> IstekOnbellegi = new();

    /// <summary><see cref="Ay"/> ile aynı sonuç; bu DbContext için her ay bir kez hesaplanır.</summary>
    internal static WebPosAyDto AyOnbellekli(KasaDbContext db, int yil, int ay)
    {
        var aylar = IstekOnbellegi.GetOrCreateValue(db);
        if (!aylar.TryGetValue((yil, ay), out var ozet))
            aylar[(yil, ay)] = ozet = Ay(db, yil, ay);
        return ozet;
    }

    /// <summary>Ayın (DonemStart o ayda, eski yinelenen grup dışı) gelir satırlarının web POS tutarı kanal başına toplanır; yalnız &gt; 0
    /// kanallar, kanal kimliğine göre sıralı, ad kanalın güncel adıdır (pasif kanal da o ay tutarı varsa katılır). Payda
    /// (<see cref="WebPosAyDto.DonemSayisi"/>) o ayın takip başlangıcı ile bugün arasında başlayan dönem sayısıdır.</summary>
    internal static WebPosAyDto Ay(KasaDbContext db, int yil, int ay)
    {
        var ayBasi = new DateOnly(yil, ay, 1);
        var aySonu = ayBasi.AddMonths(1).AddDays(-1);
        // Tutarlar SQLite'ta metin saklandığı için > 0 süzmesi ve toplama bellekte yapılır.
        var satirlar = db.Gelenler.AsNoTracking()
            .Where(g => !g.EskiYinelenenGrup && g.KanalId != null && g.DonemStart >= ayBasi && g.DonemStart <= aySonu)
            .Select(g => new { g.DonemStart, KanalId = g.KanalId!.Value, g.WebPosTutarTl })
            .ToList()
            .Where(g => g.WebPosTutarTl > 0)
            .ToList();
        var adlar = db.Kanallar.AsNoTracking().ToDictionary(k => k.Id, k => k.Ad);
        var kanallar = satirlar.GroupBy(g => g.KanalId).OrderBy(g => g.Key)
            .Select(g => new WebPosKanalDto(g.Key, adlar.GetValueOrDefault(g.Key, ""), g.Sum(x => x.WebPosTutarTl)))
            .ToList();
        var takipBaslangic = db.Ayarlar.AsNoTracking().Select(a => a.TakipBaslangic).First();
        var bas = takipBaslangic > ayBasi ? takipBaslangic : ayBasi;
        var bugun = db.Bugunu();
        var son = bugun < aySonu ? bugun : aySonu;
        var donemSayisi = bas > son ? 0 : DonemUretici.Uret(bas, son).Count;
        // Girilen dönem payda ile aynı aralıktan sayılır ([bas, son]; aralık boşsa 0): ileri tarihli ya da takip başlangıcından önceki dönem
        // Toplam ve Kanallar'da kalır (kural 1) ama "girilen dönem"e girmez.
        var girilenDonem = bas > son ? 0 : satirlar.Where(g => g.DonemStart >= bas && g.DonemStart <= son).Select(g => g.DonemStart).Distinct().Count();
        return new WebPosAyDto(yil, ay, kanallar.Sum(k => k.WebPosTutarTl), girilenDonem, donemSayisi, kanallar);
    }

    /// <summary>tr-TR "MMMM yyyy" (ör. "Aralık 2026"): kullanıcıya dönük ay adı.</summary>
    internal static string AyAdi(int yil, int ay) => new DateOnly(yil, ay, 1).ToString("MMMM yyyy", Tr);
}
