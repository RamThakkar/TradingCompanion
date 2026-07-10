using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Calculates technical indicators
/// </summary>
public interface ITechnicalIndicatorService
{
    decimal CalculateEMA(IEnumerable<Candle> candles, int period);
    decimal CalculateATR(IEnumerable<Candle> candles, int period);
    decimal CalculateADX(IEnumerable<Candle> candles, int period);
    decimal CalculateRSI(IEnumerable<Candle> candles, int period);
    decimal CalculateVWAP(IEnumerable<Candle> candles);

    decimal GetPreviousDayHigh(IEnumerable<DailyData> dailyData);
    decimal GetPreviousDayLow(IEnumerable<DailyData> dailyData);
    decimal GetPreviousDayOpen(IEnumerable<DailyData> dailyData);
    decimal GetPreviousDayClose(IEnumerable<DailyData> dailyData);

    bool IsBullishTrend(decimal price, decimal ema);
    bool IsBearishTrend(decimal price, decimal ema);
    bool IsSqueeze(decimal price, decimal ema, decimal threshold = 0.003m);
    bool IsOverbought(decimal rsi, decimal threshold = 70);
    bool IsOversold(decimal rsi, decimal threshold = 30);

    // ===== FIBONACCI =====

    /// <summary>
    /// Calculate Fibonacci retracement levels from Previous Day High/Low.
    /// Returns levels: 23.6%, 38.2%, 50%, 61.8%, 78.6%
    /// </summary>
    FibonacciLevels CalculateFibonacciLevels(decimal high, decimal low, bool isBullishDay);

    /// <summary>
    /// Check if a price is near any Fibonacci level (within tolerance).
    /// Returns the nearest level name (e.g., "61.8%") or "None".
    /// </summary>
    string GetNearestFibLevel(decimal price, FibonacciLevels levels, decimal tolerancePercent = 0.003m);
}

/// <summary>
/// Fibonacci retracement levels calculated from a price range.
/// </summary>
public class FibonacciLevels
{
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Range { get; set; }
    public bool IsBullish { get; set; }

    /// <summary>23.6% retracement</summary>
    public decimal Level236 { get; set; }
    /// <summary>38.2% retracement (key level)</summary>
    public decimal Level382 { get; set; }
    /// <summary>50% retracement (key level)</summary>
    public decimal Level500 { get; set; }
    /// <summary>61.8% retracement (GOLDEN RATIO - strongest)</summary>
    public decimal Level618 { get; set; }
    /// <summary>78.6% retracement</summary>
    public decimal Level786 { get; set; }
}