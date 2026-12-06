namespace Kasa.Api.Servisler;

/// <summary>Aynı anda okunabilen Excel belgesi sırası (en çok 2; dolu ise beklemeden 429). Uygulama örneğine özgüdür
/// (DI tekili): süreç içindeki başka bir sunucu örneğinin okumaları bu sırayı doldurmaz.</summary>
public sealed class ExcelOkumaSirasi
{
    private readonly SemaphoreSlim Sira = new(2, 2);

    public async Task<T> Isle<T>(Func<T> oku, CancellationToken ct)
    {
        if (!await Sira.WaitAsync(0, ct))
            throw new ExcelOkumaException("Başka belgeler okunuyor. Kısa süre sonra tekrar deneyin.", 429);
        try
        { return await Task.Run(oku, ct); }
        finally { Sira.Release(); }
    }
}
