namespace TradingCompanion.BuildingBlocks.Extensions;

/// <summary>
/// DateTime extension methods for trading-specific date operations.
/// </summary>
public static class DateTimeExtensions
{
    private static readonly TimeZoneInfo IstTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");

    /// <summary>Convert UTC to Indian Standard Time.</summary>
    public static DateTime ToIST(this DateTime utcTime)
        => TimeZoneInfo.ConvertTimeFromUtc(utcTime, IstTimeZone);

    /// <summary>Convert IST to UTC.</summary>
    public static DateTime ToUTC(this DateTime istTime)
        => TimeZoneInfo.ConvertTimeToUtc(istTime, IstTimeZone);

    /// <summary>Check if current time is within Indian market hours (9:15 AM - 3:30 PM IST).</summary>
    public static bool IsMarketHours(this DateTime utcTime)
    {
        var ist = utcTime.ToIST();
        var time = ist.TimeOfDay;
        return time >= new TimeSpan(9, 15, 0) && time <= new TimeSpan(15, 30, 0)
               && ist.DayOfWeek != DayOfWeek.Saturday
               && ist.DayOfWeek != DayOfWeek.Sunday;
    }

    /// <summary>Check if the date is a weekday (Mon-Fri).</summary>
    public static bool IsWeekday(this DateTime date)
        => date.DayOfWeek != DayOfWeek.Saturday && date.DayOfWeek != DayOfWeek.Sunday;

    /// <summary>Get market open time (9:15 AM IST) for a given date.</summary>
    public static DateTime MarketOpen(this DateTime date)
        => date.Date.AddHours(9).AddMinutes(15);

    /// <summary>Get market close time (3:30 PM IST) for a given date.</summary>
    public static DateTime MarketClose(this DateTime date)
        => date.Date.AddHours(15).AddMinutes(30);

    /// <summary>Get start of week (Monday).</summary>
    public static DateTime StartOfWeek(this DateTime date)
    {
        var diff = (7 + (date.DayOfWeek - DayOfWeek.Monday)) % 7;
        return date.AddDays(-diff).Date;
    }

    /// <summary>Get start of month.</summary>
    public static DateTime StartOfMonth(this DateTime date)
        => new(date.Year, date.Month, 1);

    /// <summary>Check if a date is the last Thursday of its month (weekly expiry).</summary>
    public static bool IsLastThursday(this DateTime date)
    {
        if (date.DayOfWeek != DayOfWeek.Thursday) return false;
        var lastDay = new DateTime(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
        while (lastDay.DayOfWeek != DayOfWeek.Thursday) lastDay = lastDay.AddDays(-1);
        return date.Date == lastDay.Date;
    }
}
