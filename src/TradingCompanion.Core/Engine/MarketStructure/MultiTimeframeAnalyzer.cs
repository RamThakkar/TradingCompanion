using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine.MarketStructure;

/// <summary>
/// Analyzes market structure across multiple timeframes.
/// Provides: Daily Bias, 1-Hour Structure, and alignment scoring.
/// 
/// Usage:
///   var mtf = new MultiTimeframeAnalyzer(indicatorService);
///   var analysis = mtf.Analyze(dailyCandles, hourlyCandles, currentPrice);
///   
///   if (analysis.IsAligned(SignalType.BuyCall)) → full confidence
///   if (analysis.IsConflicting(SignalType.BuyCall)) → reduce confidence by 15%
/// </summary>
public class MultiTimeframeAnalyzer
{
    private readonly ITechnicalIndicatorService _indicatorService;

    public MultiTimeframeAnalyzer(ITechnicalIndicatorService indicatorService)
    {
        _indicatorService = indicatorService;
    }

    /// <summary>
    /// Analyze market structure from Daily + 1-Hour data.
    /// Call this ONCE per signal evaluation cycle (not per setup).
    /// </summary>
    public MTFAnalysis Analyze(
        IReadOnlyList<Candle> dailyCandles,
        IReadOnlyList<Candle> hourlyCandles,
        decimal currentPrice)
    {
        var analysis = new MTFAnalysis
        {
            CurrentPrice = currentPrice,
            AnalyzedAt = DateTime.UtcNow
        };

        // ===== DAILY BIAS =====
        if (dailyCandles.Count >= 20)
        {
            var dailyEma20 = _indicatorService.CalculateEMA(dailyCandles, 20);
            var distancePercent = dailyEma20 > 0 ? (currentPrice - dailyEma20) / dailyEma20 : 0;

            if (distancePercent > 0.005m) // > 0.5% above EMA = Bullish
                analysis.DailyBias = TrendDirection.Bullish;
            else if (distancePercent < -0.005m) // > 0.5% below EMA = Bearish
                analysis.DailyBias = TrendDirection.Bearish;
            else
                analysis.DailyBias = TrendDirection.Neutral;

            analysis.DailyEma20 = dailyEma20;
        }

        // ===== 1-HOUR STRUCTURE =====
        if (hourlyCandles.Count >= 4)
        {
            var last4 = hourlyCandles.TakeLast(4).ToList();

            // Check for Higher Highs + Higher Lows (uptrend)
            var isHH = last4[3].High > last4[2].High && last4[2].High > last4[1].High;
            var isHL = last4[3].Low > last4[2].Low && last4[2].Low > last4[1].Low;

            // Check for Lower Highs + Lower Lows (downtrend)
            var isLH = last4[3].High < last4[2].High && last4[2].High < last4[1].High;
            var isLL = last4[3].Low < last4[2].Low && last4[2].Low < last4[1].Low;

            if (isHH && isHL)
                analysis.HourlyStructure = TrendDirection.Bullish;
            else if (isLH && isLL)
                analysis.HourlyStructure = TrendDirection.Bearish;
            else
                analysis.HourlyStructure = TrendDirection.Range;

            // Hourly EMA for reference
            analysis.HourlyEma20 = hourlyCandles.Count >= 20
                ? _indicatorService.CalculateEMA(hourlyCandles, 20)
                : 0;
        }

        return analysis;
    }

    /// <summary>
    /// Build "hourly candles" from 15-min candles (4 × 15min = 1 hour).
    /// Call this if you only have 15-min data stored.
    /// </summary>
    public static IReadOnlyList<Candle> Build1HourCandles(IReadOnlyList<Candle> fifteenMinCandles)
    {
        var hourly = new List<Candle>();

        var grouped = fifteenMinCandles
            .GroupBy(c => new DateTime(c.Timestamp.Year, c.Timestamp.Month, c.Timestamp.Day, c.Timestamp.Hour, 0, 0))
            .Where(g => g.Count() >= 3); // Need at least 3 of 4 candles for a valid hour

        foreach (var group in grouped.OrderBy(g => g.Key))
        {
            var candles = group.OrderBy(c => c.Timestamp).ToList();
            hourly.Add(new Candle
            {
                SymbolId = candles.First().SymbolId,
                TimeFrame = TimeFrame.Daily, // Reusing as pseudo-hourly
                Timestamp = group.Key,
                Open = candles.First().Open,
                High = candles.Max(c => c.High),
                Low = candles.Min(c => c.Low),
                Close = candles.Last().Close,
                Volume = candles.Sum(c => c.Volume)
            });
        }

        return hourly;
    }
}

/// <summary>
/// Result of Multi-Timeframe Analysis.
/// </summary>
public class MTFAnalysis
{
    public decimal CurrentPrice { get; set; }
    public DateTime AnalyzedAt { get; set; }

    // Daily
    public TrendDirection DailyBias { get; set; } = TrendDirection.Neutral;
    public decimal DailyEma20 { get; set; }

    // 1-Hour
    public TrendDirection HourlyStructure { get; set; } = TrendDirection.Range;
    public decimal HourlyEma20 { get; set; }

    /// <summary>
    /// Check if a signal direction is aligned with ALL higher timeframes.
    /// Returns true if both Daily and 1H support the signal direction.
    /// </summary>
    public bool IsFullyAligned(SignalType signalType)
    {
        var signalDirection = signalType == SignalType.BuyCall
            ? TrendDirection.Bullish
            : TrendDirection.Bearish;

        return DailyBias == signalDirection && HourlyStructure == signalDirection;
    }

    /// <summary>
    /// Check if signal direction CONFLICTS with higher timeframes.
    /// True if BOTH daily and hourly are OPPOSITE to signal.
    /// </summary>
    public bool IsConflicting(SignalType signalType)
    {
        var opposite = signalType == SignalType.BuyCall
            ? TrendDirection.Bearish
            : TrendDirection.Bullish;

        return DailyBias == opposite && HourlyStructure == opposite;
    }

    /// <summary>
    /// Calculate confidence adjustment based on alignment.
    /// +10 if fully aligned, -15 if conflicting, 0 if partial/neutral.
    /// </summary>
    public decimal GetConfidenceAdjustment(SignalType signalType)
    {
        if (IsFullyAligned(signalType)) return 10m;
        if (IsConflicting(signalType)) return -15m;

        // Partial alignment: one TF aligns, one is neutral/range
        var signalDir = signalType == SignalType.BuyCall ? TrendDirection.Bullish : TrendDirection.Bearish;
        if (DailyBias == signalDir || HourlyStructure == signalDir) return 5m;

        return 0m;
    }

    /// <summary>Human-readable summary.</summary>
    public string Summary =>
        $"Daily: {DailyBias} | 1H: {HourlyStructure} | " +
        $"EMA20 Daily: {DailyEma20:F2} | EMA20 1H: {HourlyEma20:F2}";
}

/// <summary>Trend direction for a timeframe.</summary>
public enum TrendDirection
{
    Bullish,
    Bearish,
    Neutral,   // Near EMA, no clear bias
    Range      // 1H specific: no HH/HL or LH/LL pattern
}
