namespace Tropascape.Services;

/// <summary>
/// Business dates use the Philippine calendar (UTC+8, no daylight saving), never the machine's local time or UTC.
/// </summary>
public static class PhilippineClock
{
    private static readonly TimeSpan PhilippineOffset = TimeSpan.FromHours(8);

    public static DateOnly Today()
    {
        return DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(PhilippineOffset).DateTime);
    }
}
