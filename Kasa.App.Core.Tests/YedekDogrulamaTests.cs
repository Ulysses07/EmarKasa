namespace Kasa.App.Core.Tests;

public sealed class YedekDogrulamaTests : IDisposable
{
    private readonly string _klasor = Directory.CreateTempSubdirectory("kasa-yedek-dogrulama-").FullName;

    public void Dispose() => Directory.Delete(_klasor, recursive: true);

    private string Yaz(byte[] zip)
    {
        var yol = Path.Combine(_klasor, Guid.NewGuid().ToString("N") + ".zip");
        File.WriteAllBytes(yol, zip);
        return yol;
    }

    [Fact]
    public void Gecerli_kendi_kendine_yeterli_yedek_kabul_edilir() =>
        Assert.Null(YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli())));

    [Fact]
    public void Gecerli_yedek_bildirim_anahtariyla_kabul_edilir() =>
        Assert.Null(YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(anahtarDahil: true))));

    [Fact]
    public void Belgesiz_yedek_kabul_edilir() =>
        Assert.Null(YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(belgeSayisi: 0))));

    [Fact]
    public void Eski_surum_belge_listesiz_kabul_edilir() =>
        Assert.Null(YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(belgeSayisi: 0, surum: "2.1.0"))));

    [Fact]
    public void Bozuk_zip_reddedilir() =>
        Assert.Equal("Yedek dosyası açılamadı (ZIP bozuk).", YedekDogrulama.Dogrula(Yaz(new byte[500].Select((_, i) => (byte)(i * 7 + 3)).ToArray())));

    [Fact]
    public void Manifest_yoksa_reddedilir() =>
        Assert.Equal("Yedekte manifest.json ya da kasa.db yok.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(manifestYok: true))));

    [Fact]
    public void Tanimadik_surum_reddedilir() =>
        Assert.Equal("Bu yedeğin biçimi tanınmıyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(surum: "9.0.0"))));

    [Fact]
    public void Kasa_db_ozeti_tutmazsa_reddedilir() =>
        Assert.Equal("Veritabanının sağlama toplamı tutmuyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(dbOzetiBozuk: true))));

    [Fact]
    public void Belge_listesi_ozeti_tutmazsa_reddedilir() =>
        Assert.Equal("Belge listesinin sağlama toplamı tutmuyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(listeOzetiBozuk: true))));

    [Fact]
    public void Gomulu_belge_eksikse_reddedilir() =>
        Assert.Equal("Yedekteki belgeler belge listesiyle eşleşmiyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(belgeSayisi: 2, gomuluSayisi: 1))));

    [Fact]
    public void Liste_dolu_ama_gomulu_yoksa_reddedilir() =>
        Assert.Equal("Yedekteki belgeler belge listesiyle eşleşmiyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(belgeSayisi: 2, gomuluSayisi: 0))));

    [Fact]
    public void Gomulu_belge_icerigi_bozuksa_reddedilir() =>
        Assert.Equal("Bir belgenin içeriği sağlama toplamıyla eşleşmiyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(icerikBozuk: true))));

    [Fact]
    public void Bildirim_anahtari_ozeti_tutmazsa_reddedilir() =>
        Assert.Equal("Bildirim anahtarının sağlama toplamı tutmuyor.", YedekDogrulama.Dogrula(Yaz(YedekZipYardimcisi.Gecerli(anahtarDahil: true, anahtarOzetiBozuk: true))));
}
