namespace Kasa.App.Core;

/// <summary>Kabuk başlığının ikinci satırı (UX taraması MN-02): açık oturumun rolü ve varsa kullanıcı adı. Ortak bilgisayarda "neden
/// kaydedemiyorum" sorusunun yanıtı menünün üstünde durur. Kullanıcı adı yalnız girişte yazılan addır: kayıtlı oturum açılışta
/// sunucu yalnız rolü bildirir, bu durumda yalnız rol yazılır.</summary>
public static class OturumEtiketi
{
    public static string Metin(Rol rol, string? kullanici)
    {
        var ad = rol switch
        {
            Rol.Editor => "Editör",
            Rol.Izleyici => "İzleyici (salt okunur)",
            _ => "Alıcı",
        };
        return string.IsNullOrWhiteSpace(kullanici) ? ad : $"{ad} · {kullanici.Trim()}";
    }
}
