using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kasa.App.Core.Tests;

/// <summary>Sunucunun 2.2.0 biçiminde (belgeler gömülü) uydurma içerikli yedek ZIP'i üretir; isteğe bağlı parametrelerle
/// tek bir alanı bozar. Yerel yedek testleri geçerli yedek baytı için bunu kullanır.</summary>
internal static class YedekZipYardimcisi
{
    private static string Hex(byte[] veri) => Convert.ToHexString(SHA256.HashData(veri));

    /// <param name="belgeSayisi">Belge listesindeki içerik sayısı.</param>
    /// <param name="gomuluSayisi">ZIP'e gömülen içerik sayısı (null: hepsi).</param>
    /// <param name="surum">Manifest sürümü.</param>
    /// <param name="manifestYok">manifest.json girdisini yazmaz.</param>
    /// <param name="dbOzetiBozuk">Manifest sha256'sını yanlış yazar.</param>
    /// <param name="listeOzetiBozuk">Manifest belgeListesiSha256'sını yanlış yazar.</param>
    /// <param name="icerikBozuk">İlk gömülü içeriğin baytlarını adındaki özete uymayacak biçimde değiştirir.</param>
    /// <param name="anahtarDahil">Bildirim anahtarı dosyasını ekler.</param>
    /// <param name="anahtarOzetiBozuk">Manifest bildirimAnahtariSha256'sını yanlış yazar.</param>
    public static byte[] Gecerli(int belgeSayisi = 2, int? gomuluSayisi = null, string surum = "2.2.0", bool manifestYok = false,
        bool dbOzetiBozuk = false, bool listeOzetiBozuk = false, bool icerikBozuk = false, bool anahtarDahil = false, bool anahtarOzetiBozuk = false)
    {
        var db = "uydurma-kasa-veritabani"u8.ToArray();
        var icerikler = Enumerable.Range(1, belgeSayisi).Select(i => Encoding.UTF8.GetBytes($"uydurma belge {i}")).ToList();
        var liste = JsonSerializer.SerializeToUtf8Bytes(new
        {
            belgeler = icerikler.Select(b => new { ozet = Hex(b), boyut = b.Length }),
            eksik = Array.Empty<string>(),
        });
        var anahtar = "{\"PublicKey\":\"uydurma-acik\",\"PrivateKey\":\"uydurma-ozel\"}"u8.ToArray();
        var manifest = new Dictionary<string, object?>
        {
            ["surum"] = surum,
            ["sha256"] = dbOzetiBozuk ? new string('0', 64) : Hex(db),
            ["belgeListesiSha256"] = listeOzetiBozuk ? new string('0', 64) : Hex(liste),
            ["belgelerGomulu"] = true,
            ["bildirimAnahtariDahil"] = anahtarDahil,
            ["bildirimAnahtariSha256"] = anahtarDahil ? (anahtarOzetiBozuk ? new string('0', 64) : Hex(anahtar)) : null,
        };

        using var akis = new MemoryStream();
        using (var zip = new ZipArchive(akis, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Yaz(string ad, byte[] veri)
            {
                using var hedef = zip.CreateEntry(ad).Open();
                hedef.Write(veri);
            }

            Yaz("kasa.db", db);
            if (!manifestYok)
                Yaz("manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest));
            if (surum == "2.2.0")
                Yaz("belgeler.json", liste);
            if (anahtarDahil)
                Yaz(".kasa-push-keys.json", anahtar);
            for (var i = 0; i < Math.Min(gomuluSayisi ?? belgeSayisi, belgeSayisi); i++)
                Yaz("belgeler/" + Hex(icerikler[i]), icerikBozuk && i == 0 ? "bozulmus icerik"u8.ToArray() : icerikler[i]);
        }
        return akis.ToArray();
    }
}
