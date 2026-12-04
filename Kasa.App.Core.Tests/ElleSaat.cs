namespace Kasa.App.Core.Tests;

/// <summary>
/// Testlerde elle ilerletilen saat; yerel saat dilimi sabit UTC+3'tür. <see cref="CreateTimer"/> ile kurulan zamanlayıcılar
/// yalnız <see cref="Ilerlet"/> sırasında, vakti gelince ve sırayla (aynı anda gelenler kayıt sırasıyla) tetiklenir.
/// </summary>
internal sealed class ElleSaat(DateTimeOffset baslangic) : TimeProvider
{
    private static readonly TimeZoneInfo Uc = TimeZoneInfo.CreateCustomTimeZone("UTC+3", TimeSpan.FromHours(3), "UTC+3", "UTC+3");

    private readonly List<SahteZamanlayici> _zamanlayicilar = [];

    public DateTimeOffset UtcNow { get; set; } = baslangic;

    /// <summary>Hâlâ kurulu (atılmamış) zamanlayıcı sayısı.</summary>
    public int ZamanlayiciSayisi => _zamanlayicilar.Count;

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => Uc;

    public override ITimer CreateTimer(TimerCallback geri, object? durum, TimeSpan ilk, TimeSpan aralik)
    {
        var z = new SahteZamanlayici(this, geri, durum);
        z.Degistir(ilk, aralik);
        _zamanlayicilar.Add(z);
        return z;
    }

    /// <summary>Saati ilerletir; arada vakti gelen her zamanlayıcıyı, saat o ana ayarlanmışken tetikler.</summary>
    public void Ilerlet(TimeSpan sure)
    {
        var hedef = UtcNow + sure;
        while (true)
        {
            var siradaki = _zamanlayicilar.Where(z => z.Sonraki is { } s && s <= hedef).OrderBy(z => z.Sonraki).FirstOrDefault();
            if (siradaki is null)
                break;
            UtcNow = siradaki.Sonraki!.Value;
            siradaki.Tetikle();
        }
        UtcNow = hedef;
    }

    private sealed class SahteZamanlayici(ElleSaat saat, TimerCallback geri, object? durum) : ITimer
    {
        private TimeSpan _aralik;

        public DateTimeOffset? Sonraki { get; private set; }

        public bool Change(TimeSpan ilk, TimeSpan aralik)
        {
            Degistir(ilk, aralik);
            return true;
        }

        public void Degistir(TimeSpan ilk, TimeSpan aralik)
        {
            _aralik = aralik;
            Sonraki = ilk == Timeout.InfiniteTimeSpan ? null : saat.UtcNow + ilk;
        }

        public void Tetikle()
        {
            Sonraki = _aralik > TimeSpan.Zero ? Sonraki + _aralik : null;
            geri(durum);
        }

        public void Dispose() => saat._zamanlayicilar.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
