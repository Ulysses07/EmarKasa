using Kasa.App.Views;

namespace Kasa.App.Core.Tests;

/// <summary>AR-04: silme onayı, kaydın silinemeyebileceği durumda sonucu söyler (kanal: geçmiş kaydı olan kanal silinemez, Aktif kapatılır).
/// Ek not yoksa ileti eskisiyle aynıdır.</summary>
public class SilmeOnayiIletisiTests
{
    [Fact]
    public void Ek_not_yoksa_ileti_degismez()
        => Assert.Equal("Kanal: MEZAT\n\nBu kayıt silinecek. Bu işlem geri alınamaz.", SilmeOnayi.Ileti("Kanal: MEZAT"));

    [Fact]
    public void Ek_not_geri_alinamaz_cumlesinden_sonra_ayri_paragraf_olur()
        => Assert.Equal("Kanal: MEZAT\n\nBu kayıt silinecek. Bu işlem geri alınamaz.\n\nBir not.", SilmeOnayi.Ileti("Kanal: MEZAT", "Bir not."));

    [Fact]
    public void Kanal_silme_onayi_Aktifi_kapatmayi_onerir()
    {
        var kaynak = GorunumOrtami.Oku("Views/AyarlarPage.xaml.cs");
        Assert.Contains("SilmeOnayi.KanalSonucu", kaynak);
        Assert.Contains("Geçmiş kaydı olan kanal silinemez", SilmeOnayi.KanalSonucu);
        Assert.Contains("Aktif", SilmeOnayi.KanalSonucu);
    }
}
