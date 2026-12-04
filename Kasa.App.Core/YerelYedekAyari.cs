namespace Kasa.App.Core;

/// <summary>"Her gün bu bilgisayara kendiliğinden al" anahtarı (yalnız bu bilgisayar). Varsayılan açıktır.</summary>
public interface IYerelYedekAyari
{
    bool Acik { get; set; }
}

/// <summary>Klasörde "yerel-yedek-kapali" işaret dosyası varsa kapalı; yoksa açık (varsayılan). Yazma hatası dışarı çıkmaz,
/// değer bu süreçte bellekte kalır.</summary>
public sealed class DosyaYerelYedekAyari(string klasor) : IYerelYedekAyari
{
    private const string IsaretAdi = "yerel-yedek-kapali";
    private readonly object _kilit = new();
    private bool? _bellek;

    private string IsaretYolu => Path.Combine(klasor, IsaretAdi);

    /// <summary>Uygulamanın bu bilgisayara özel klasöründeki (<see cref="YerelKlasor.Yol"/>) ayar.</summary>
    public static DosyaYerelYedekAyari Varsayilan() => new(YerelKlasor.Yol);

    public bool Acik
    {
        get
        {
            lock (_kilit)
            {
                if (_bellek is { } bellek)
                    return bellek;
                try
                {
                    return !File.Exists(IsaretYolu);
                }
                catch (Exception) { return true; }
            }
        }
        set
        {
            lock (_kilit)
            {
                try
                {
                    if (value)
                        File.Delete(IsaretYolu);
                    else
                    {
                        Directory.CreateDirectory(klasor);
                        File.WriteAllBytes(IsaretYolu, []);
                    }
                    _bellek = null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _bellek = value;
                }
            }
        }
    }
}
