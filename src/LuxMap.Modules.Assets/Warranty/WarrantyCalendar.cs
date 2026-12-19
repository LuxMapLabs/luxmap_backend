using LuxMap.Shared.Contracts.Warranty;
using Microsoft.Extensions.Configuration;

namespace LuxMap.Modules.Assets.Warranty;

/// <summary>
/// BE-31 settings. <c>Assets:Warranty:ExpiringWithinDays</c> in appsettings (default 90, drift W-3); a restart applies it.
/// </summary>
public sealed record WarrantyOptions
{
    public const string SectionName = "Assets:Warranty";

    /// <summary>
    /// Read from <c>WorkOrders:Agenda:TimeZone</c>, NOT from this section: the communes' zone is configured once, and a
    /// second key could make "today" here differ from "tonight" on the agenda.
    /// </summary>
    public const string TimeZoneKey = "WorkOrders:Agenda:TimeZone";

    public const string DefaultTimeZone = "Asia/Ho_Chi_Minh";

    public int ExpiringWithinDays { get; init; } = 90;

    /// <summary>IANA zone whose calendar date is "today". Every pilot commune is in Vietnam.</summary>
    public string TimeZone { get; init; } = DefaultTimeZone;

    /// <summary>
    /// Reads ONLY the window from <see cref="SectionName"/>; the zone always comes from <see cref="TimeZoneKey"/> (or the default)
    /// — never from <c>Assets:Warranty:TimeZone</c>, which a plain bind would quietly accept as a second zone.
    /// </summary>
    public static WarrantyOptions From(IConfiguration configuration) => new()
    {
        ExpiringWithinDays = configuration.GetValue<int?>($"{SectionName}:{nameof(ExpiringWithinDays)}") ?? 90,
        TimeZone = configuration[TimeZoneKey] ?? DefaultTimeZone,
    };

    /// <summary>An unknown zone or an out-of-range window would mislabel every lamp, so startup STOPS.</summary>
    public void Validate()
    {
        _ = new WarrantyWindow(DateOnly.MinValue, ExpiringWithinDays);
        Zone();
    }

    /// <summary>The instant calendar day <paramref name="day"/> ends in the communes' zone.</summary>
    public DateTime EndOfDayUtc(DateOnly day)
        => TimeZoneInfo.ConvertTimeToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue), Zone());

    public TimeZoneInfo Zone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(TimeZone); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException($"{TimeZoneKey} '{TimeZone}' is not a known time zone.", e);
        }
    }
}

/// <summary>Today's <see cref="WarrantyWindow"/>, from the configured zone and the injected clock.</summary>
public sealed class WarrantyCalendar(WarrantyOptions options, TimeProvider clock)
{
    public int DefaultExpiringWithinDays => options.ExpiringWithinDays;

    public DateTime EndOfDayUtc(DateOnly day) => options.EndOfDayUtc(day);

    /// <param name="expiringWithinDays">Overrides the configured window for one request (<c>within_days</c>).</param>
    /// <param name="today">A past report's day, read in place of today (<c>as_of</c>).</param>
    public WarrantyWindow Window(int? expiringWithinDays = null, DateOnly? today = null)
        => new(today ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), options.Zone()).DateTime),
            expiringWithinDays ?? options.ExpiringWithinDays);
}
