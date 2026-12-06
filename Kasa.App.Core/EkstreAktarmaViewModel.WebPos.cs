using Kasa.ApiClient;

namespace Kasa.App.Core;

// Web POS oranına göre dağılımın dayanağı (docs/specs/2026-12-01-webpos-komisyon-orani.md): satırın tarihinin ayında kanalların web POS tutarları.
public partial class EkstreAktarmaViewModel
{
    /// <summary>Ay başına bir istek: aynı aydaki satırlar aynı yanıtı paylaşır (süren istek de); belge yenilenince ve oturum kapanınca boşalır.</summary>
    private readonly Dictionary<(int Yil, int Ay), Task<WebPosAyDto>> _webPosAylari = new();
    /// <summary>Alınamayan aylar: sunucu kapalıyken her düzenlemede yeniden istenmez. Yeniden deneme noktası: belge yenilenince
    /// ("Yenile", belge yeniden açma, kaydetme sonrası yansıtma) ve oturum kapanınca bu küme de boşalır.</summary>
    private readonly HashSet<(int Yil, int Ay)> _webPosBasarisizAylar = new();

    /// <summary>Satır web POS oranındayken tarihinin ayının dayanağını getirir ve satıra yazar (<see cref="EkstreSatirEditor.WebPosDayanagi"/>).
    /// Alınamazsa satır bunu söyler; kayıt engellenmez, sunucu kendi hesabını yapar.</summary>
    public async Task WebPosAyiniYukleAsync(EkstreSatirEditor satir)
    {
        if (!EditorMu || !satir.WebPosMu || !satir.WebPosAySorgusu(out var yil, out var ay))
            return;
        var n = OturumNesli;
        if (_webPosBasarisizAylar.Contains((yil, ay)))
        {
            satir.WebPosAyi = null;
            satir.WebPosAyiAlinamadiYaz(yil, ay, true);
            return;
        }
        if (!_webPosAylari.TryGetValue((yil, ay), out var istek))
            _webPosAylari[(yil, ay)] = istek = finans.WebPosAyAsync(yil, ay);
        WebPosAyDto? sonuc = null;
        try
        { sonuc = await istek; }
        catch (Exception)
        {
            // Dayanak yalnız gösterimdir (zaman aşımı, bozuk gövde dahil her hata): satır bunu söyler, kayıt engellenmez.
            // Hatalı yanıt önbellekte kalmaz ama ay başarısız diye anılır: belge yenilenene kadar aynı ay yeniden istenmez.
            if (_webPosAylari.TryGetValue((yil, ay), out var kayitli) && kayitli == istek)
            {
                _webPosAylari.Remove((yil, ay));
                _webPosBasarisizAylar.Add((yil, ay));
            }
        }
        // Bu arada oturum değiştiyse ya da satır başka aya geçtiyse yanıt satıra yazılmaz.
        if (!Gecerli(n) || !satir.WebPosMu || !satir.WebPosAySorgusu(out var simdikiYil, out var simdikiAy) || (simdikiYil, simdikiAy) != (yil, ay))
            return;
        satir.WebPosAyi = sonuc;
        satir.WebPosAyiAlinamadiYaz(yil, ay, sonuc is null);
    }
}
