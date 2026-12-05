using System.IO.Compression;
using Kasa.App.Core;
using Kasa.ApiClient;

namespace Kasa.Sozlesme.Tests;

/// <summary>Yerel yedek (docs/specs/2026-12-05-yerel-yedek.md): gerçek sunucunun indirilen yedeği masaüstü doğrulayıcısından geçer.</summary>
public class YerelYedekSozlesmeTests : SozlesmeTemeli
{
    [Fact]
    [SozlesmeKapsami(nameof(IAlisApi.AlisOlusturAsync), nameof(IYonetimApi.BelgeYukleAsync), nameof(IYonetimApi.YedekIndirAsync))]
    public async Task Gercek_sunucu_yedegi_belgeleriyle_dogrulanir()
    {
        var ct = TestContext.Current.CancellationToken;
        var editor = await Editor();
        await editor.Kasa.AyarGuncelleAsync(new AyarYaz(Baslangic, 1000m));
        await editor.Alis.AliciOlusturAsync(new AliciYaz("yedek-alici", "Yedek Alıcısı", "alici-sifre-1"));
        var alici = Istemci();
        await alici.Kasa.LoginAsync("yedek-alici", "alici-sifre-1");
        var alis = await alici.Alis.AlisOlusturAsync(new AlisYaz(0, Bugun, "Tedarikçi", null, [new AlisKalemYaz("Mal", 100m, [new(1, 100m)])]));
        await alici.Yonetim.BelgeYukleAsync(alis.Id, "fatura.pdf", "application/pdf", "%PDF-1.7 uydurma fatura"u8.ToArray(), cancellationToken: ct);

        var klasor = Directory.CreateTempSubdirectory("kasa-yerel-yedek-sozlesme-").FullName;
        try
        {
            var yol = Path.Combine(klasor, "yedek.zip");
            await using (var dosya = File.Create(yol))
                await editor.Yonetim.YedekIndirAsync(dosya, ct);
            Assert.Null(YedekDogrulama.Dogrula(yol));
            using (var arsiv = ZipFile.OpenRead(yol))
                Assert.Contains(arsiv.Entries, e => e.FullName.StartsWith("belgeler/", StringComparison.Ordinal));

            // kasa.db'nin tek baytı değişir: ZIP'i yeniden yazarak (girdiler sıkıştırılmış olabilir).
            var bozuk = Path.Combine(klasor, "bozuk.zip");
            using (var kaynak = ZipFile.OpenRead(yol))
            using (var hedef = ZipFile.Open(bozuk, ZipArchiveMode.Create))
                foreach (var girdi in kaynak.Entries)
                {
                    using var okunan = girdi.Open();
                    using var bellek = new MemoryStream();
                    okunan.CopyTo(bellek);
                    var veri = bellek.ToArray();
                    if (girdi.FullName == "kasa.db")
                        veri[^1] ^= 0xFF;
                    using var yazilan = hedef.CreateEntry(girdi.FullName).Open();
                    yazilan.Write(veri);
                }
            Assert.Equal("Veritabanının sağlama toplamı tutmuyor.", YedekDogrulama.Dogrula(bozuk));
        }
        finally
        {
            Directory.Delete(klasor, recursive: true);
        }
    }
}
