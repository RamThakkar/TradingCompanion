using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// STAGE 0 — Day Classification Engine
/// 
/// Runs BEFORE any setup is allowed to fire. Classifies the trading day as:
/// - TrendDay: directional moves expected, ORB/breakout setups active
/// - RangeDay: sideways expected, only fade/compression setups allowed
/// - VolatileEventDay: high volatility (expiry, RBI, etc.), special rules
/// - LowVolatilityDay: very quiet, minimal trading, tight targets only
///
/// This is the #1 fix for the 30% win rate — it prevents trend-day setups
/// from firing on range days (which is where most losses came from).
///
/// Implementable conditions (6 of 10 from spec):
/// 1. Gap size vs ATR
/// 2. VIX level vs 10-day avg
/// 3. VIX % change from previous close
/// 5. First 15-min range vs 20-day avg
/// 6. First 30-min directional bias
/// 7. First 15-min volume vs 20-day avg (NOW AVAILABLE with futures volume)
/// 10. Expiry/event day flag
///
/// Not implementable yet (need external data):
/// 4. GIFT Nifty overnight move
/// 8. IV Percentile of ATM options
/// 9. Global cues alignment
/// </summary>
public class DayClassificationEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<DayClassificationEngine> _logger;

    public DayClassificationEngine(
        ITechnicalIndicatorService indicatorService,
        ILogger<DayClassificationEngine> logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Classify today's market character based on available data.
    /// Call this after first 30 minutes of market data (9:45 AM IST).
    /// 
    /// Returns a DayClassification with the type + confidence + reasoning.
    /// </summary>
    public DayClassification Classify(
        string symbol,
        IReadOnlyList<Candle> todayCandles,      // Today's 5-min candles so far
        IReadOnlyList<Candle> historicalCandles,  // Last 20 days of 5-min candles (for averages)
        DailyData dailyData,                     // Yesterday's OHLC + indicators
        decimal currentVix,                      // Live VIX value
        decimal previousVix,                     // Yesterday's VIX close
        bool isExpiryDay)
    {
        var result = new DayClassification
        {
            Symbol = symbol,
            ClassifiedAt = DateTime.UtcNow,
            Conditions = new List<string>()
        };

        int trendScore = 0;   // Points toward Trend Day
        int rangeScore = 0;   // Points toward Range Day
        int volatileScore = 0; // Points toward Volatile-Event Day

        var atr = dailyData.ATR14 > 0 ? dailyData.ATR14 : 200; // Fallback

        // ===== CONDITION 1: Gap size vs ATR =====
        if (todayCandles.Count > 0 && dailyData.PDC > 0)
        {
            var todayOpen = todayCandles.First().Open;
            var gap = Math.Abs(todayOpen - dailyData.PDC);
            var gapRatio = gap / atr;

            if (gapRatio >= 0.4m)
            {
                trendScore += 2;
                volatileScore += 1;
                result.Conditions.Add($"Gap {gap:F0}pts ({gapRatio:F2}×ATR) — volatility bias");
            }
            else if (gapRatio < 0.15m)
            {
                rangeScore += 2;
                result.Conditions.Add($"Flat open ({gap:F0}pts, {gapRatio:F2}×ATR) — range bias");
            }
            else
            {
                result.Conditions.Add($"Moderate gap ({gap:F0}pts, {gapRatio:F2}×ATR) — neutral");
            }
        }

        // ===== CONDITION 2: VIX vs 10-day average =====
        // Using VIX level relative to a baseline (we don't have 10-day VIX avg stored, use 15 as neutral)
        if (currentVix > 0)
        {
            if (currentVix > 18)
            {
                volatileScore += 2;
                trendScore += 1;
                result.Conditions.Add($"VIX {currentVix:F1} (elevated) — expect big moves");
            }
            else if (currentVix < 12)
            {
                rangeScore += 2;
                result.Conditions.Add($"VIX {currentVix:F1} (low) — expect compression");
            }
            else
            {
                result.Conditions.Add($"VIX {currentVix:F1} (moderate)");
            }
        }

        // ===== CONDITION 3: VIX % change from previous =====
        if (currentVix > 0 && previousVix > 0)
        {
            var vixChange = (currentVix - previousVix) / previousVix * 100;
            if (Math.Abs(vixChange) > 3)
            {
                volatileScore += 2;
                trendScore += 1;
                result.Conditions.Add($"VIX moved {vixChange:F1}% — volatility day signal");
            }
        }

        // ===== CONDITION 5: First 15-min range vs 20-day average =====
        if (todayCandles.Count >= 3)
        {
            var first15MinCandles = todayCandles.Take(3).ToList(); // 3 × 5-min = 15 min
            var first15Range = first15MinCandles.Max(c => c.High) - first15MinCandles.Min(c => c.Low);

            // Calculate 20-day average first-15-min range from historical data
            var avg15Range = CalculateAvgFirst15MinRange(historicalCandles);

            if (avg15Range > 0)
            {
                var rangeRatio = first15Range / avg15Range;
                if (rangeRatio >= 1.3m)
                {
                    trendScore += 2;
                    result.Conditions.Add($"First 15-min range {first15Range:F0}pts ({rangeRatio:F1}× avg) — expanded, trend bias");
                }
                else if (rangeRatio <= 0.6m)
                {
                    rangeScore += 2;
                    result.Conditions.Add($"First 15-min range {first15Range:F0}pts ({rangeRatio:F1}× avg) — compressed, range bias");
                }
                else
                {
                    result.Conditions.Add($"First 15-min range {first15Range:F0}pts ({rangeRatio:F1}× avg) — normal");
                }
            }
        }

        // ===== CONDITION 6: First 30-min directional bias =====
        if (todayCandles.Count >= 6)
        {
            var first30MinCandles = todayCandles.Take(6).ToList(); // 6 × 5-min = 30 min
            var bullishCount = first30MinCandles.Count(c => c.Close > c.Open);
            var bearishCount = first30MinCandles.Count(c => c.Close < c.Open);
            var maxDir = Math.Max(bullishCount, bearishCount);
            var dirPct = (decimal)maxDir / first30MinCandles.Count * 100;

            if (dirPct >= 70)
            {
                trendScore += 3; // Strong signal
                var dir = bullishCount > bearishCount ? "bullish" : "bearish";
                result.Conditions.Add($"30-min directional: {dirPct:F0}% {dir} candles — strong trend bias");
            }
            else if (dirPct <= 50)
            {
                rangeScore += 1;
                result.Conditions.Add($"30-min mixed: {dirPct:F0}% same direction — indecisive");
            }
        }

        // ===== CONDITION 7: First 15-min volume vs 20-day avg =====
        if (todayCandles.Count >= 3)
        {
            var first15Volume = todayCandles.Take(3).Sum(c => c.Volume);
            var avgFirst15Volume = CalculateAvgFirst15MinVolume(historicalCandles);

            if (avgFirst15Volume > 0 && first15Volume > 0)
            {
                var volumeRatio = first15Volume / avgFirst15Volume;
                if (volumeRatio >= 1.3m)
                {
                    trendScore += 2;
                    result.Conditions.Add($"First 15-min volume {volumeRatio:F1}× avg — high conviction");
                }
                else if (volumeRatio <= 0.6m)
                {
                    rangeScore += 2;
                    result.Conditions.Add($"First 15-min volume {volumeRatio:F1}× avg — low conviction, range bias");
                }
            }
        }

        // ===== CONDITION 10: Expiry/event day =====
        if (isExpiryDay)
        {
            volatileScore += 3;
            result.Conditions.Add("EXPIRY DAY — volatile-event override");
        }

        // ===== DETERMINE DAY TYPE =====
        _logger.LogInformation(
            "DayClassification {Symbol}: Trend={T}, Range={R}, Volatile={V}",
            symbol, trendScore, rangeScore, volatileScore);

        if (volatileScore >= 4 || isExpiryDay)
        {
            result.DayType = DayType.VolatileEventDay;
            result.Confidence = Math.Min(95, 50 + volatileScore * 10);
        }
        else if (trendScore >= rangeScore + 2)
        {
            result.DayType = DayType.TrendDay;
            result.Confidence = Math.Min(90, 50 + (trendScore - rangeScore) * 10);
        }
        else if (rangeScore >= trendScore + 2)
        {
            if (rangeScore >= 5)
            {
                result.DayType = DayType.LowVolatilityDay;
                result.Confidence = Math.Min(85, 50 + rangeScore * 8);
            }
            else
            {
                result.DayType = DayType.RangeDay;
                result.Confidence = Math.Min(80, 50 + (rangeScore - trendScore) * 10);
            }
        }
        else
        {
            // Ambiguous — default to Range (safer: prevents bad trades)
            result.DayType = DayType.RangeDay;
            result.Confidence = 40;
            result.Conditions.Add("Ambiguous — defaulting to Range (safer)");
        }

        _logger.LogInformation(
            "Day classified: {Symbol} = {Type} (confidence {Conf}%)",
            symbol, result.DayType, result.Confidence);

        return result;
    }

    /// <summary>Calculate average first-15-min range over historical data.</summary>
    private decimal CalculateAvgFirst15MinRange(IReadOnlyList<Candle> historicalCandles)
    {
        if (historicalCandles.Count < 20) return 0;

        // Filter to market-hours candles only (exclude ghost candles from overnight)
        var marketHoursOnly = historicalCandles
            .Where(c => c.Timestamp.TimeOfDay >= new TimeSpan(9, 14, 0)
                     && c.Timestamp.TimeOfDay <= new TimeSpan(15, 31, 0))
            .ToList();

        if (marketHoursOnly.Count < 20) return 0;

        // Group by date, take first 3 candles of each day (first 15 min on 5-min TF)
        var dailyRanges = marketHoursOnly
            .GroupBy(c => c.Timestamp.Date)
            .Where(g => g.Count() >= 3)
            .Select(g =>
            {
                var first3 = g.OrderBy(c => c.Timestamp).Take(3).ToList();
                return first3.Max(c => c.High) - first3.Min(c => c.Low);
            })
            .Where(r => r > 0)
            .ToList();

        return dailyRanges.Count > 0 ? dailyRanges.Average() : 0;
    }

    /// <summary>Calculate average first-15-min volume over historical data.</summary>
    private decimal CalculateAvgFirst15MinVolume(IReadOnlyList<Candle> historicalCandles)
    {
        if (historicalCandles.Count < 20) return 0;

        var marketHoursOnly = historicalCandles
            .Where(c => c.Timestamp.TimeOfDay >= new TimeSpan(9, 14, 0)
                     && c.Timestamp.TimeOfDay <= new TimeSpan(15, 31, 0))
            .ToList();

        if (marketHoursOnly.Count < 20) return 0;

        var dailyVolumes = marketHoursOnly
            .GroupBy(c => c.Timestamp.Date)
            .Where(g => g.Count() >= 3)
            .Select(g =>
            {
                var first3 = g.OrderBy(c => c.Timestamp).Take(3).ToList();
                return first3.Sum(c => c.Volume);
            })
            .Where(v => v > 0)
            .ToList();

        return dailyVolumes.Count > 0 ? dailyVolumes.Average() : 0;
    }
}

/// <summary>Day type classification result.</summary>
public class DayClassification
{
    public string Symbol { get; set; } = string.Empty;
    public DayType DayType { get; set; }
    public int Confidence { get; set; }
    public DateTime ClassifiedAt { get; set; }
    public List<string> Conditions { get; set; } = new();

    /// <summary>Is this day type suitable for ORB/breakout setups?</summary>
    public bool AllowsBreakoutSetups => DayType == DayType.TrendDay || DayType == DayType.VolatileEventDay;

    /// <summary>Is this day type suitable for compression/range breakout setups?</summary>
    public bool AllowsCompressionSetups => true; // Setup 5 works on all day types

    /// <summary>Should position size be reduced?</summary>
    public bool ReduceSize => DayType == DayType.LowVolatilityDay || Confidence < 50;
}

/// <summary>Day type enum — gates which setups can fire.</summary>
public enum DayType
{
    /// <summary>Strong directional move expected. ORB + Trend setups active.</summary>
    TrendDay = 1,

    /// <summary>Sideways expected. Only compression/fade setups allowed.</summary>
    RangeDay = 2,

    /// <summary>High volatility — expiry, RBI, budget. Special rules apply.</summary>
    VolatileEventDay = 3,

    /// <summary>Very quiet day. Minimal trading, tight targets.</summary>
    LowVolatilityDay = 4
}
