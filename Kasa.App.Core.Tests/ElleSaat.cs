namespace Kasa.App.Core.Tests;

/// <summary>Testlerde elle ilerletilen saat; yerel saat dilimi sabit UTC+3'tür.</summary>
internal sealed class ElleSaat(DateTimeOffset baslangic) : TimeProvider
{
    private static readonly TimeZoneInfo Uc = TimeZoneInfo.CreateCustomTimeZone("UTC+3", TimeSpan.FromHours(3), "UTC+3", "UTC+3");

    public DateTimeOffset UtcNow { get; set; } = baslangic;

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => Uc;
}
