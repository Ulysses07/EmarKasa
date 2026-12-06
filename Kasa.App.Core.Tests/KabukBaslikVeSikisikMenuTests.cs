namespace Kasa.App.Core.Tests;

/// <summary>UX taraması MN-02 (kabuk başlığının ikinci satırı rolü ve kullanıcıyı söyler) ve MN-03 (alçak pencerede menü sıkışır).</summary>
public class KabukBaslikVeSikisikMenuTests
{
    [Theory]
    [InlineData(Rol.Editor, null, "Editör")]
    [InlineData(Rol.Editor, "  ", "Editör")]
    [InlineData(Rol.Editor, "musa", "Editör · musa")]
    [InlineData(Rol.Izleyici, null, "İzleyici (salt okunur)")]
    [InlineData(Rol.Izleyici, " ortak ", "İzleyici (salt okunur) · ortak")]
    [InlineData(Rol.Alici, null, "Alıcı")]
    public void Oturum_etiketi_rolu_ve_varsa_kullaniciyi_yazar(Rol rol, string? kullanici, string beklenen)
        => Assert.Equal(beklenen, OturumEtiketi.Metin(rol, kullanici));

    [Fact]
    public void Menu_varsayilan_olarak_rahat_olculerde_durur()
    {
        var menu = new MenuModeli();
        menu.Goster(SekmeModeli.Bolumler(Rol.Editor));
        Assert.All(menu.Ogeler, o => Assert.Equal(MenuModeli.OgeYuksekligi, o.Yukseklik));
        Assert.Equal(38, MenuModeli.OgeYuksekligi);
    }

    [Fact]
    public void Sikisik_menu_ogeleri_ve_grup_bosluklarini_kucultur_ve_geri_alir()
    {
        var menu = new MenuModeli();
        menu.Goster(SekmeModeli.Bolumler(Rol.Editor));
        var grup = menu.Gruplar[1];
        var rahatBosluk = grup.BaslikUst;

        menu.Sikisik = true;
        Assert.All(menu.Ogeler, o => Assert.Equal(MenuModeli.SikisikOgeYuksekligi, o.Yukseklik));
        Assert.Equal(32, MenuModeli.SikisikOgeYuksekligi);
        Assert.True(grup.BaslikUst < rahatBosluk);

        menu.Sikisik = false;
        Assert.All(menu.Ogeler, o => Assert.Equal(MenuModeli.OgeYuksekligi, o.Yukseklik));
        Assert.Equal(rahatBosluk, grup.BaslikUst);
    }

    [Fact]
    public void Sikisik_menu_yeniden_kurulunca_korunur()
    {
        var menu = new MenuModeli { Sikisik = true };
        menu.Goster(SekmeModeli.Bolumler(Rol.Izleyici));
        Assert.All(menu.Ogeler, o => Assert.Equal(MenuModeli.SikisikOgeYuksekligi, o.Yukseklik));
    }

    [Theory]
    [InlineData(700, true)]
    [InlineData(819, true)]
    [InlineData(820, false)]
    [InlineData(1080, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void Pencere_yuksekligi_esigin_altindaysa_menu_sikisiktir(double yukseklik, bool beklenen)
        => Assert.Equal(beklenen, MenuModeli.SikisikMi(yukseklik));
}
