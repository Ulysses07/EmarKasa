using Kasa.Core;
using Kasa.Core.Kodlar;

namespace Kasa.Api;

/// <summary>
/// Yazma gövdelerindeki gider türü alanının ortak kuralı (docs/specs/2026-12-02-gider-turleri.md "API"): alanı hiç göndermeyen
/// (eski) istemci kayıtlı türü bozmaz; boş dize türü temizler; başka her değer kullanıcının seçebildiği türlerden biri olmalıdır
/// (kaynaktan gelen türler yalnız sistem tarafından yazılır).
/// </summary>
internal static class GiderTuruGirdisi
{
    internal const string ListedeYok = "Gider türü listede yok.";
    internal const string SuzgecIletisi = "Gider türü süzgeci geçersiz.";

    /// <param name="gelen">Gövdedeki değer: null = alan yok, "" = temizle.</param>
    /// <param name="mevcut">Kayıtlı tür (düzenlemede); yeni kayıtta yok sayılır.</param>
    /// <param name="yeniKayit">Yeni kayıt: alan yoksa <paramref name="varsayilan"/> yazılır.</param>
    /// <param name="varsayilan">Yeni kaydın kaynağa göre varsayılan türü.</param>
    internal static (string? Deger, string? Hata) Coz(string? gelen, string? mevcut, bool yeniKayit, string? varsayilan = null)
    {
        if (gelen is null)
            return (yeniKayit ? varsayilan : mevcut, null);
        if (gelen.Length == 0)
            return (null, null);
        return GiderTuruListesi.SecilebilirMi(gelen) ? (gelen, null) : (null, ListedeYok);
    }
}
