using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Kasa.App.Core;

/// <summary>
/// Yerel yedek için indirilen yedek ZIP'inin geçerli ve eksiksiz olup olmadığını denetler. Kurallar sunucu tarafındaki
/// <c>deploy/restore_backup.py</c> <c>restore()</c> ile aynıdır (docs/specs/2026-12-05-yerel-yedek.md): manifest, <c>kasa.db</c>
/// özeti, bildirim anahtarı özeti ve 2.2.0 biçiminde belge listesi ile gömülü <c>belgeler/&lt;özet&gt;</c> girdileri. Özetler
/// manifestte büyük harf onaltılıktır; karşılaştırma büyük/küçük harfe bakmaz.
/// </summary>
public static class YedekDogrulama
{
    private const string ManifestAdi = "manifest.json";
    private const string VeritabaniAdi = "kasa.db";
    private const string BelgeListesiAdi = "belgeler.json";
    private const string AnahtarAdi = ".kasa-push-keys.json";
    private const string GomuluOnek = "belgeler/";
    private const long AzamiManifestBayti = 8192;

    /// <summary>Yedek geçerliyse <c>null</c>; değilse nedenini (kullanıcıya gösterilebilir Türkçe ileti) döner.</summary>
    public static string? Dogrula(string zipYolu)
    {
        try
        {
            using var arsiv = ZipFile.OpenRead(zipYolu);
            return Denetle(arsiv);
        }
        catch (InvalidDataException)
        {
            return "Yedek dosyası açılamadı (ZIP bozuk).";
        }
    }

    private static string? Denetle(ZipArchive arsiv)
    {
        var manifestGirdisi = arsiv.GetEntry(ManifestAdi);
        var veritabani = arsiv.GetEntry(VeritabaniAdi);
        if (manifestGirdisi is null || veritabani is null)
            return "Yedekte manifest.json ya da kasa.db yok.";
        if (manifestGirdisi.Length > AzamiManifestBayti)
            return ManifestGecersiz;

        JsonDocument manifest;
        try
        {
            using var akis = manifestGirdisi.Open();
            manifest = JsonDocument.Parse(akis);
        }
        catch (JsonException)
        {
            return ManifestGecersiz;
        }
        using (manifest)
        {
            var kok = manifest.RootElement;
            if (kok.ValueKind != JsonValueKind.Object)
                return ManifestGecersiz;

            var surum = Metin(kok, "surum");
            if (surum is not ("2.0.0" or "2.1.0" or "2.2.0"))
                return "Bu yedeğin biçimi tanınmıyor.";
            if (!OzetEsit(Ozet(veritabani), Metin(kok, "sha256")))
                return "Veritabanının sağlama toplamı tutmuyor.";
            if (AnahtarHatasi(arsiv, kok) is { } anahtarHatasi)
                return anahtarHatasi;
            return surum == "2.2.0" ? BelgeHatasi(arsiv, kok) : null;
        }
    }

    private const string ManifestGecersiz = "Yedek bilgisi (manifest.json) geçersiz.";

    private static string? AnahtarHatasi(ZipArchive arsiv, JsonElement manifest)
    {
        const string Hata = "Bildirim anahtarının sağlama toplamı tutmuyor.";
        if (arsiv.GetEntry(AnahtarAdi) is { } anahtar)
            return OzetEsit(Ozet(anahtar), Metin(manifest, "bildirimAnahtariSha256")) ? null : Hata;
        return manifest.TryGetProperty("bildirimAnahtariDahil", out var dahil) && dahil.ValueKind == JsonValueKind.True ? Hata : null;
    }

    private static string? BelgeHatasi(ZipArchive arsiv, JsonElement manifest)
    {
        if (arsiv.GetEntry(BelgeListesiAdi) is not { } listeGirdisi || !OzetEsit(Ozet(listeGirdisi), Metin(manifest, "belgeListesiSha256")))
            return "Belge listesinin sağlama toplamı tutmuyor.";

        const string Eslesmiyor = "Yedekteki belgeler belge listesiyle eşleşmiyor.";
        HashSet<string> liste;
        try
        {
            using var akis = listeGirdisi.Open();
            using var belge = JsonDocument.Parse(akis);
            liste = belge.RootElement.GetProperty("belgeler").EnumerateArray()
                .Select(b => b.GetProperty("ozet").GetString()!.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or NullReferenceException)
        {
            return Eslesmiyor;
        }

        var gomulu = arsiv.Entries.Where(e => e.FullName.StartsWith(GomuluOnek, StringComparison.Ordinal) && e.FullName.Length > GomuluOnek.Length).ToList();
        if (gomulu.Any(e => !OzetKalibi(e.FullName[GomuluOnek.Length..])))
            return Eslesmiyor;
        var gomuluOzetler = gomulu.Select(e => e.FullName[GomuluOnek.Length..]).ToHashSet(StringComparer.Ordinal);
        var gomuluBeklenen = manifest.TryGetProperty("belgelerGomulu", out var g) && g.ValueKind == JsonValueKind.True;
        if (gomuluOzetler.Count > 0 ? !gomuluOzetler.SetEquals(liste) : gomuluBeklenen && liste.Count > 0)
            return Eslesmiyor;

        foreach (var girdi in gomulu)
            if (!OzetEsit(Ozet(girdi), girdi.FullName[GomuluOnek.Length..]))
                return "Bir belgenin içeriği sağlama toplamıyla eşleşmiyor.";
        return null;
    }

    private static bool OzetKalibi(string ad) => ad.Length == 64 && ad.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'F'));

    private static string? Metin(JsonElement nesne, string ad) =>
        nesne.TryGetProperty(ad, out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;

    private static bool OzetEsit(string hesaplanan, string? beklenen) => string.Equals(hesaplanan, beklenen, StringComparison.OrdinalIgnoreCase);

    /// <summary>Girdinin SHA-256'sı, akışla (belleğe yüklenmeden) hesaplanır; büyük harf onaltılık.</summary>
    private static string Ozet(ZipArchiveEntry girdi)
    {
        using var akis = girdi.Open();
        using var ozet = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var tampon = new byte[81920];
        int okunan;
        while ((okunan = akis.Read(tampon, 0, tampon.Length)) > 0)
            ozet.AppendData(tampon, 0, okunan);
        return Convert.ToHexString(ozet.GetHashAndReset());
    }
}
