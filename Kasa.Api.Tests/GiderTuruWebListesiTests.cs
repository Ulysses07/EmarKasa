using Kasa.Core;

namespace Kasa.Api.Tests;

/// <summary>Web arayüzünün gider türü listesi (Kasa.Api/wwwroot/ui-core.js GIDER_TURLERI) sunucu listesiyle (<see cref="GiderTuruListesi"/>)
/// aynı kodları, aynı görünen adları ve aynı sırayı taşır (docs/specs/2026-12-02-gider-turleri.md "Kabul": masaüstü ve web aynı listeyi gösterir).</summary>
public class GiderTuruWebListesiTests
{
    private static string UiCekirdegi()
    {
        for (var dizin = new DirectoryInfo(AppContext.BaseDirectory); dizin is not null; dizin = dizin.Parent)
        {
            var yol = Path.Combine(dizin.FullName, "Kasa.Api", "wwwroot", "ui-core.js");
            if (File.Exists(yol))
                return File.ReadAllText(yol);
        }
        throw new FileNotFoundException("Kasa.Api/wwwroot/ui-core.js bulunamadı.");
    }

    [Fact]
    public void Web_listesi_sunucu_listesiyle_ayni()
    {
        var js = UiCekirdegi();
        var baslangic = js.IndexOf("export const GIDER_TURLERI", StringComparison.Ordinal);
        Assert.True(baslangic >= 0, "ui-core.js içinde GIDER_TURLERI yok.");

        var konum = baslangic;
        foreach (var kod in GiderTuruListesi.Secilebilir)
        {
            var satir = $"{kod}: '{GiderTuruListesi.Ad(kod)}'";
            var bulunan = js.IndexOf(satir, konum, StringComparison.Ordinal);
            Assert.True(bulunan >= 0, $"GIDER_TURLERI içinde (sırayla) yok: {satir}");
            konum = bulunan + satir.Length;
        }
        // Liste tam bu kadardır: bir sonraki kayıt, sabitin kapanışından önce gelmez.
        var kapanis = js.IndexOf("};", baslangic, StringComparison.Ordinal);
        Assert.True(konum <= kapanis, "GIDER_TURLERI kaynak listesinden fazla ya da farklı sıralı kayıt taşıyor.");
        Assert.Equal(GiderTuruListesi.Secilebilir.Count, js[baslangic..kapanis].Split('\n').Count(s => s.Contains(": '")));
    }

    [Fact]
    public void Kaynagindan_gelen_turlerin_adi_ve_belirlenmemis_adi_webde_ayni()
    {
        var js = UiCekirdegi();
        foreach (var kod in GiderTuruListesi.Tumu.Except(GiderTuruListesi.Secilebilir))
            Assert.Contains($"{kod}: '{GiderTuruListesi.Ad(kod)}'", js);
        Assert.Contains($"'{GiderTuruListesi.Ad(null)}'", js);
    }
}
