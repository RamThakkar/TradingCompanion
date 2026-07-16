namespace TradingCompanion.Core.Engine;

/// <summary>
/// Centralized time helper for TradingCompanion.
/// 
/// RULES:
/// 1. ALL market-hours checks use IST (India Standard Time = UTC + 5:30)
/// 2. DB stores timestamps in UTC (Entity Framework default)
/// 3. When reading candles from DB for engine logic, convert to IST first
/// 4. When displaying to user, always IST
/// 5. When storing to DB, always UTC
/// 
/// The EC2 server timezone is IST, so DateTime.Now returns IST.
/// Docker containers may return UTC for DateTime.Now — always use this helper.
/// </summary>
public static class TimeHelper
{
    private static readonly TimeSpan IstOffset = TimeSpan.FromHours(5.5);

    /// <summary>Current time in IST. Use this instead of DateTime.Now everywhere.</summary>
    public static DateTime NowIST => DateTime.UtcNow.Add(IstOffset);

    /// <summary>Today's date in IST.</summary>
    public static DateTime TodayIST => NowIST.Date;

    /// <summary>Convert UTC timestamp to IST.</summary>
    public static DateTime ToIST(DateTime utcTimestamp) => utcTimestamp.Add(IstOffset);

    /// <summary>Convert IST timestamp to UTC (for DB storage).</summary>
    public static DateTime ToUTC(DateTime istTimestamp) => istTimestamp.Subtract(IstOffset);

    /// <summary>Get IST TimeOfDay from a UTC timestamp (for market-hours checks).</summary>
    public static TimeSpan ISTTimeOfDay(DateTime utcTimestamp) => ToIST(utcTimestamp).TimeOfDay;

    /// <summary>Get day key in format "SYMBOL_yyyy-MM-dd" using IST date.</summary>
    public static string GetDayKey(string symbol) => $"{symbol}_{NowIST:yyyy-MM-dd}";

    /// <summary>Get day key from a specific UTC timestamp.</summary>
    public static string GetDayKey(string symbol, DateTime utcTimestamp)
        => $"{symbol}_{ToIST(utcTimestamp):yyyy-MM-dd}";

    /// <summary>Is the given UTC time within market hours (9:15-15:30 IST, weekday)?</summary>
    public static bool IsMarketHours(DateTime utcTime)
    {
        var ist = ToIST(utcTime);
        return ist.TimeOfDay >= new TimeSpan(9, 15, 0)
            && ist.TimeOfDay <= new TimeSpan(15, 30, 0)
            && ist.DayOfWeek != DayOfWeek.Saturday
            && ist.DayOfWeek != DayOfWeek.Sunday;
    }

    /// <summary>Is the given UTC time within signal generation hours (9:20-15:15 IST)?</summary>
    public static bool IsSignalHours(DateTime utcTime)
    {
        var ist = ToIST(utcTime);
        return ist.TimeOfDay >= new TimeSpan(9, 20, 0)
            && ist.TimeOfDay < new TimeSpan(15, 15, 0)
            && ist.DayOfWeek != DayOfWeek.Saturday
            && ist.DayOfWeek != DayOfWeek.Sunday;
    }
}
