namespace LuxMap.Modules.Statistics;

/// <summary>
/// When automatic reports are due: Monday 07:00 for the seven nights before, and the 1st at 07:00 for the month before,
/// both on the communes' clock.
/// </summary>
internal static class ReportCalendar
{
    private const int SendHour = 7;

    /// <summary>The latest due instant at or before <paramref name="now"/>, with the nights it covers.</summary>
    public static (DateTime DueUtc, DateOnly From, DateOnly To) Latest(ReportDispatchKind kind, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var today = DateOnly.FromDateTime(local);
        var start = kind == ReportDispatchKind.Weekly
            ? today.AddDays(-(((int)today.DayOfWeek + 6) % 7))
            : new DateOnly(today.Year, today.Month, 1);
        if (Due(start, zone) > now.UtcDateTime) start = Step(kind, start, -1);
        return (Due(start, zone), Step(kind, start, -1), start.AddDays(-1));
    }

    public static DateTime Next(ReportDispatchKind kind, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (_, _, to) = Latest(kind, now, zone);
        return Due(Step(kind, to.AddDays(1), 1), zone);
    }

    private static DateOnly Step(ReportDispatchKind kind, DateOnly start, int by)
        => kind == ReportDispatchKind.Weekly ? start.AddDays(7 * by) : start.AddMonths(by);

    private static DateTime Due(DateOnly day, TimeZoneInfo zone)
        => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(SendHour, 0)), zone);
}
