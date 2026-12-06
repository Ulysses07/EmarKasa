using System.Globalization;

namespace Kasa.App.Core;

/// <summary>Ayarlar sayfasının dört bölümü (D11; sayfada bu sırayla, başlıklarla ayrılır).</summary>
public enum AyarlarBolumu { Genel, Kanallar, Kullanicilar, YedekVeSurum }

/// <summary>Ayarlar sayfasının bir bölümüne gezinme isteği: Alışlar'daki "Alıcı hesapları →" //ayarlar?Bolum=kullanicilar rotasına
/// gider (<see cref="Rota"/>); sayfa sorguyu <see cref="Iste"/> ile alır, veriler yüklenip yerleşince <see cref="Tuket"/> ile bölüme
/// kaydırır. Shell zaten görünen sayfaya gezinmede OnAppearing çağırmayabilir: sayfa görünürken (<see cref="Gorunuyor"/>) gelen
/// istek hemen uygulanır, görünmezken sonraki görünüşte (OnAppearing) uygulanır. İstek bir kez tüketilir.</summary>
public sealed class AyarlarBolumIstegi
{
    public const string Anahtar = "Bolum";

    /// <summary>Sayfa şu an görünüyor mu (sayfa OnAppearing'de true, OnDisappearing'de false yazar).</summary>
    public bool Gorunuyor { get; set; }

    /// <summary>Uygulanmayı bekleyen bölüm; yoksa null.</summary>
    public AyarlarBolumu? Bekleyen { get; private set; }

    public static string Rota(AyarlarBolumu bolum) => $"//ayarlar?{Anahtar}={bolum.ToString().ToLowerInvariant()}";

    /// <summary>Sorgudaki bölümü bekleyen istek olarak alır (geçersiz ya da eksik değer yok sayılır, bekleyen istek silinmez). Sayfa
    /// görünüyorsa true döner: istek hemen uygulanmalıdır.</summary>
    public bool Iste(IDictionary<string, object> sorgu)
    {
        if (!sorgu.TryGetValue(Anahtar, out var deger))
            return false;
        var metin = Convert.ToString(deger, CultureInfo.InvariantCulture);
        var bolum = Enum.GetValues<AyarlarBolumu>().Cast<AyarlarBolumu?>().FirstOrDefault(b => string.Equals(b.ToString(), metin, StringComparison.OrdinalIgnoreCase));
        if (bolum is null)
            return false;
        Bekleyen = bolum;
        return Gorunuyor;
    }

    /// <summary>Bekleyen bölümü verir ve temizler (bir kez); yoksa null.</summary>
    public AyarlarBolumu? Tuket()
    {
        var bolum = Bekleyen;
        Bekleyen = null;
        return bolum;
    }
}
