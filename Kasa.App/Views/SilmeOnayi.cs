namespace Kasa.App.Views;

internal static class SilmeOnayi
{
    /// <summary>Kanal silme onayının sonuç notu (AR-04): geçmiş kaydı olan kanal sunucuda silinemez; yolu söylenir.</summary>
    public const string KanalSonucu = "Geçmiş kaydı olan kanal silinemez; bu durumda kanalı düzenleyip \"Aktif\"i kapatın.";

    /// <summary>Onay iletisi; <paramref name="sonuc"/> verilirse geri alınamaz cümlesinden sonra ayrı paragraf olarak eklenir.</summary>
    public static string Ileti(string kayit, string? sonuc = null)
        => $"{kayit}\n\nBu kayıt silinecek. Bu işlem geri alınamaz." + (string.IsNullOrWhiteSpace(sonuc) ? "" : $"\n\n{sonuc}");

    public static async Task GosterAsync(Page sayfa, Button dugme, string kayit, Func<Task> sil, string? sonuc = null)
    {
        dugme.IsEnabled = false;
        try
        {
            if (await sayfa.DisplayAlertAsync("Kaydı sil", Ileti(kayit, sonuc), "Sil", "Vazgeç"))
                await sil();
        }
        finally { dugme.IsEnabled = true; }
    }
}
