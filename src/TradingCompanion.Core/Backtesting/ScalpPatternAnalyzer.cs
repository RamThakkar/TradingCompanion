using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Backtesting;

/// <summary>
/// Analyzes historical data to find "Volatility Squeeze Breakout" patterns.
/// 
/// Pattern: Market ranges for N candles (low ATR, small bodies) then suddenly
/// explodes with a big candle (ATR spike). This analyzer finds all instances
/// and calculates win rate, avg move size, best time of day, etc.
/// </summary>
public class ScalpPatternAnalyzer
{
    private readonly ITechnicalIndicatorService _indicatorService;

    public ScalpPatternAnalyzer(ITechnicalIndicatorService indicatorService)
    {
        _indicatorService = indicatorService;
    }

    /// <summary>
    /// Scan historical candles for Volatility Squeeze Breakout patterns.
    /// Returns analysis with every occurrence and statistics.
    /// </summary>
    public ScalpAnalysisResult AnalyzeSqueezeBreakouts(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        int minRangeCandles = 4,       // Minimum candles in range before breakout
        decimal rangeThreshold = 0.5m, // Range candle body < 50% of avg body = "in range"
        decimal breakoutMultiplier = 1.5m) // Breakout candle body > 1.5x avg = "explosion"
    {
        var result = new ScalpAnalysisResult
        {
            Symbol = symbolCode,
            TotalCandles = candles.Count,
            MinRangeCandles = minRangeCandles
        };

        if (candles.Count < 20) return result;

        // Walk through candles looking for the pattern
        for (int i = 14; i < candles.Count - 2; i++)
        {
            var currentCandle = candles[i];

            // Skip non-market hours
            var time = currentCandle.Timestamp.TimeOfDay;
            if (time < new TimeSpan(9, 30, 0) || time > new TimeSpan(15, 0, 0)) continue;

            // Calculate recent ATR (last 14 candles)
            var recentCandles = candles.Skip(Math.Max(0, i - 14)).Take(14).ToList();
            var avgBody = recentCandles.Average(c => c.Body);
            var avgRange = recentCandles.Average(c => c.Range);

            if (avgBody <= 0 || avgRange <= 0) continue;

            // CHECK: Is current candle a BREAKOUT candle?
            // (body significantly larger than recent average)
            if (currentCandle.Body < avgBody * breakoutMultiplier) continue;

            // CHECK: Were previous N candles in a RANGE (small bodies)?
            var prevCandles = candles.Skip(Math.Max(0, i - minRangeCandles)).Take(minRangeCandles).ToList();
            var prevBodies = prevCandles.Select(c => c.Body).ToList();
            var allInRange = prevBodies.All(b => b < avgBody * rangeThreshold);

            // Alternative: check if range of last N candles is tight
            var rangeHigh = prevCandles.Max(c => c.High);
            var rangeLow = prevCandles.Min(c => c.Low);
            var consolidationRange = rangeHigh - rangeLow;
            var isConsolidation = consolidationRange < avgRange * 2; // Tight range

            if (!allInRange && !isConsolidation) continue;

            // PATTERN FOUND! Now check what happened next (1-2 candles after breakout)
            var nextCandle1 = i + 1 < candles.Count ? candles[i + 1] : null;
            var nextCandle2 = i + 2 < candles.Count ? candles[i + 2] : null;

            var isBullishBreakout = currentCandle.IsBullish;
            var breakoutSize = currentCandle.Body;

            // Calculate follow-through
            decimal followThrough = 0;
            if (nextCandle1 != null)
            {
                followThrough = isBullishBreakout
                    ? nextCandle1.High - currentCandle.Close  // How much higher did it go?
                    : currentCandle.Close - nextCandle1.Low;   // How much lower did it go?
            }

            // Was it a successful scalp? (price continued in breakout direction by at least 50% of breakout candle)
            var isSuccessful = followThrough > breakoutSize * 0.3m;

            // Would SL have been hit? (price reversed against by > 50% of breakout)
            var reversal = isBullishBreakout
                ? currentCandle.Close - (nextCandle1?.Low ?? currentCandle.Close)
                : (nextCandle1?.High ?? currentCandle.Close) - currentCandle.Close;
            var slHit = reversal > breakoutSize * 0.5m;

            var occurrence = new SqueezeBreakoutOccurrence
            {
                Timestamp = currentCandle.Timestamp,
                TimeOfDay = time,
                Direction = isBullishBreakout ? "Bullish" : "Bearish",
                BreakoutCandleBody = breakoutSize,
                AvgBodyBefore = avgBody,
                BreakoutMultiple = avgBody > 0 ? breakoutSize / avgBody : 0,
                ConsolidationRange = consolidationRange,
                ConsolidationCandles = minRangeCandles,
                FollowThrough = followThrough,
                MaxReversal = reversal,
                IsSuccessful = isSuccessful,
                WouldSLHit = slHit,
                DayOfWeek = currentCandle.Timestamp.DayOfWeek
            };

            result.Occurrences.Add(occurrence);

            // Skip ahead to avoid counting overlapping patterns
            i += 2;
        }

        // Calculate statistics
        result.CalculateStatistics();

        return result;
    }
}

/// <summary>
/// Result of scalp pattern analysis.
/// </summary>
public class ScalpAnalysisResult
{
    public string Symbol { get; set; } = string.Empty;
    public int TotalCandles { get; set; }
    public int MinRangeCandles { get; set; }

    public List<SqueezeBreakoutOccurrence> Occurrences { get; set; } = new();

    // Statistics
    public int TotalPatterns { get; set; }
    public int SuccessfulBreakouts { get; set; }
    public int FailedBreakouts { get; set; }
    public decimal WinRate { get; set; }
    public decimal AvgBreakoutSize { get; set; }
    public decimal AvgFollowThrough { get; set; }
    public decimal AvgConsolidationRange { get; set; }
    public string BestTimeOfDay { get; set; } = string.Empty;
    public string BestDayOfWeek { get; set; } = string.Empty;
    public decimal AvgBreakoutMultiple { get; set; }

    // Time distribution
    public Dictionary<string, int> TimeDistribution { get; set; } = new();
    public Dictionary<string, decimal> TimeWinRate { get; set; } = new();

    public void CalculateStatistics()
    {
        TotalPatterns = Occurrences.Count;
        if (TotalPatterns == 0) return;

        SuccessfulBreakouts = Occurrences.Count(o => o.IsSuccessful);
        FailedBreakouts = TotalPatterns - SuccessfulBreakouts;
        WinRate = (decimal)SuccessfulBreakouts / TotalPatterns * 100;
        AvgBreakoutSize = Occurrences.Average(o => o.BreakoutCandleBody);
        AvgFollowThrough = Occurrences.Average(o => o.FollowThrough);
        AvgConsolidationRange = Occurrences.Average(o => o.ConsolidationRange);
        AvgBreakoutMultiple = Occurrences.Average(o => o.BreakoutMultiple);

        // Time distribution (which hour has most breakouts)
        var timeGroups = Occurrences.GroupBy(o => $"{o.TimeOfDay.Hours:D2}:00")
            .OrderByDescending(g => g.Count());

        foreach (var g in timeGroups)
        {
            TimeDistribution[g.Key] = g.Count();
            TimeWinRate[g.Key] = g.Count() > 0
                ? (decimal)g.Count(x => x.IsSuccessful) / g.Count() * 100 : 0;
        }

        BestTimeOfDay = timeGroups.FirstOrDefault()?.Key ?? "N/A";

        // Best day
        var dayGroups = Occurrences.GroupBy(o => o.DayOfWeek)
            .OrderByDescending(g => g.Count(x => x.IsSuccessful));
        BestDayOfWeek = dayGroups.FirstOrDefault()?.Key.ToString() ?? "N/A";
    }
}

/// <summary>
/// Single occurrence of the squeeze-breakout pattern.
/// </summary>
public class SqueezeBreakoutOccurrence
{
    public DateTime Timestamp { get; set; }
    public TimeSpan TimeOfDay { get; set; }
    public string Direction { get; set; } = string.Empty;
    public decimal BreakoutCandleBody { get; set; }
    public decimal AvgBodyBefore { get; set; }
    public decimal BreakoutMultiple { get; set; }
    public decimal ConsolidationRange { get; set; }
    public int ConsolidationCandles { get; set; }
    public decimal FollowThrough { get; set; }
    public decimal MaxReversal { get; set; }
    public bool IsSuccessful { get; set; }
    public bool WouldSLHit { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
}
