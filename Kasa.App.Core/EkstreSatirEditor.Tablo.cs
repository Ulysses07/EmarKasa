using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core;

// Hareket penceresinin tablo hücreleri (docs/specs/2026-11-26-ekstre-hareket-penceresi.md §2): tür · kanal, doldurmanın kaynağı ve işaretli tutar.
public partial class EkstreSatirEditor
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>"Gider · Genel", "Gider · PERAKENDE, MEZAT"; türü seçilmemiş satırda "—".</summary>
    public string TurKanalMetni => Kayitli ? "Kaydedildi" : YokSayildi ? "Yok sayıldı"
        : IslemTuru is not { } tur ? "—" : DagilimMetni() is { Length: > 0 } dagilim ? $"{tur.Ad} · {dagilim}" : tur.Ad;

    // ---- Web POS oranı (docs/specs/2026-12-01-webpos-komisyon-orani.md) ----

    /// <summary>Satır komisyonu kanallara web POS oranında bölünecek (kanal seçilmez; sunucu o ayın web POS tutarlarıyla böler).</summary>
    public bool WebPosMu => DagilimTuru?.Kod == DagilimBicimleri.WebPosOrani;
    /// <summary>Satırın tarihinin ayının web POS dayanağı (<see cref="EkstreAktarmaViewModel.WebPosAyiniYukleAsync"/> doldurur).</summary>
    [ObservableProperty] private WebPosAyDto? _webPosAyi;
    /// <summary>Dayanağı alınamayan ay (kayıt engellenmez; sunucu yine hesaplar); satırın tarihi başka aya geçince uyarı kalkar.</summary>
    private (int Yil, int Ay)? _webPosAlinamayanAy;
    /// <summary>Dayanak satırın şimdiki tarihinin ayı için sunucudan alınamadı.</summary>
    public bool WebPosAyiAlinamadi => _webPosAlinamayanAy is { } hata && WebPosAySorgusu(out var yil, out var ay) && hata == (yil, ay);
    /// <summary>İstek sonucunu yazar: <paramref name="alinamadi"/> ise o ayın dayanağı alınamadı, değilse uyarı kalkar.</summary>
    public void WebPosAyiAlinamadiYaz(int yil, int ay, bool alinamadi)
    {
        _webPosAlinamayanAy = alinamadi ? (yil, ay) : null;
        OnPropertyChanged(nameof(WebPosAyiAlinamadi));
    }

    /// <summary>Satırın tarihinin ayı; tarih yıl-ay-gün biçiminde değilse ya da sunucunun kabul ettiği 2000-2100 yıllarının dışındaysa
    /// (yazılırken 0002-12-05 gibi) false: sunucu o istekleri 400 yapar.</summary>
    public bool WebPosAySorgusu(out int yil, out int ay)
    {
        var tamam = DateOnly.TryParseExact(TarihMetni.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var tarih)
            && tarih.Year is >= 2000 and <= 2100;
        (yil, ay) = tamam ? (tarih.Year, tarih.Month) : (0, 0);
        return tamam;
    }

    /// <summary>Oranın dayanağı: "Aralık 2026 web POS (girilen dönem 3/5): TOPTAN 1.000.000,00 ₺ · MEZAT 1.000.000,00 ₺ → %50 / %50"; o ay web POS
    /// tutarı yoksa kayıt denemesinden önce uyarı. Web POS oranı seçili değilse, dayanak gelmediyse ya da satırın tarihi başka aya geçtiyse null.</summary>
    public string? WebPosDayanagi
    {
        get
        {
            if (!WebPosMu || !WebPosAySorgusu(out var yil, out var ay))
                return null;
            if (WebPosAyi is not { } a || a.Yil != yil || a.Ay != ay)
                return WebPosAyiAlinamadi ? "Web POS dayanağı alınamadı; kayıtta sunucu oranı hesaplar." : null;
            var adi = new DateTime(yil, ay, 1).ToString("MMMM yyyy", Tr);
            if (a.Toplam <= 0)
                return $"{adi} için web POS tutarı girilmemiş. Önce o ayın haftalık kanal gelirlerine web POS tutarını girin.";
            return $"{adi} web POS (girilen dönem {a.GirilenDonem}/{a.DonemSayisi}): "
                + string.Join(" · ", a.Kanallar.Select(k => $"{k.Kanal} {Bicim.Tl(k.WebPosTutarTl)} ₺"))
                + " → " + string.Join(" / ", a.Kanallar.Select(k => "%" + Math.Round(100m * k.WebPosTutarTl / a.Toplam, 1).ToString("0.#", Tr)));
        }
    }

    private string DagilimMetni() => DagilimTuru?.Kod switch
    {
        DagilimBicimleri.Genel => "Genel",
        DagilimBicimleri.WebPosOrani => "Web POS oranı",
        DagilimBicimleri.Esit or DagilimBicimleri.Ozel => string.Join(", ", Paylar.Select(p => p.Kanal?.Ad).OfType<string>()),
        _ => ""
    };

    /// <summary>Satırı neyin doldurduğu: "hafıza", "yapay zekâ", "kural", "ERP12"; elle ya da okuyucunun önerisiyle kalan satırda boş.
    /// Yapay zekâ önerisi varsayılanla aynıysa da boştur (<see cref="YapayZekaVarsayilanda"/>).</summary>
    public string KaynakEtiketi => Kapali ? ""
        : _erpden ? "ERP12"
        : _hafizadan && HafizaVar ? "hafıza"
        : _hafizadan && YapayZekaVar ? YapayZekaVarsayilanda ? "" : "yapay zekâ"
        : Oneri is { Durum: "Oneri" } o && IslemTuru?.Kod == o.IslemTuru ? "kural"
        : "";

    /// <summary>Yapay zekâ belgeden okunan türü değiştirmedi ve kanal seçmedi (yalnız genel kasa ya da türün kendi dağılımı): satırların
    /// çoğu böyle dolar, etiket bilgi taşımaz (docs/specs/2026-11-26-slop-temizligi.md §9). Yapay zekânın düzelttiği açıklama sayılmaz,
    /// açıklama sütununda görünür. Yapay zekânın çalıştığı pencerenin durum satırında bir kez yazar.</summary>
    private bool YapayZekaVarsayilanda => Oneri is { } o && o.IslemTuru == Kaynak.OnerilenIslem && o.KanalIds.Count == 0
        && o.DagilimTuru is null or DagilimBicimleri.Genel or DagilimBicimleri.Otomatik;

    /// <summary>Açıklama hücresi: kapanan satırda kaydedilen (düzeltilmiş olabilir) açıklama, bekleyende düzenlenen açıklama.</summary>
    public string AciklamaGosterimi => Kayit?.Veri.Aciklama ?? Aciklama;

    private string? _aramaMetni;
    /// <summary>Aramanın karşılaştırdığı metin (görünen açıklama ve PDF açıklaması, sadeleşmiş); açıklama değişince yeniden hesaplanır.</summary>
    internal string AramaMetni => _aramaMetni ??= Sade(AciklamaGosterimi) + "\n" + Sade(Kaynak.Aciklama);
    private void AramaMetniniUnut() => _aramaMetni = null;

    /// <summary>Karşılaştırma biçimi: Türkçe i/ı ve aksanlar sadeleşir, büyük harf.</summary>
    internal static string Sade(string metin) => new string(metin.Replace('ı', 'i').Replace('İ', 'I').Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToUpperInvariant();

    /// <summary>Tablo hücrelerini yeniden okutur: doldurmanın kaynağı (hafıza, yapay zekâ, ERP12) alanlardan sonra belli olur, hücre bildirimleri
    /// o anda eski değeri verir.</summary>
    public void GosterimiYenile()
    {
        foreach (var ad in new[] { nameof(KontrolNedeni), nameof(TurKanalMetni), nameof(KaynakEtiketi), nameof(TutarGosterimi) })
            OnPropertyChanged(ad);
    }

    /// <summary>Tarih hücresi ("27.09"): kapanan satırda kaydedilen tarih, bekleyende düzenlenen tarih; okunamayan tarihte boş.</summary>
    public string TarihGosterimi => Kayit is { } kayit ? kayit.Veri.Tarih.ToString("dd.MM", Tr)
        : DateOnly.TryParseExact(TarihMetni.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var tarih) ? tarih.ToString("dd.MM", Tr) : "";

    /// <summary>Tutar yönüyle: giriş "+1.500,00", çıkış "−553,15", yönü belirsiz işaretsiz.</summary>
    public string TutarGosterimi => EtkinTutar is not { } tutar ? ""
        : EtkinYon switch { "Giris" => "+", "Cikis" => "−", _ => "" } + tutar.ToString("N2", Tr);
}
