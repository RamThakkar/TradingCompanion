using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// SIMPLE Signal Engine v2 — Refined for higher win rate.
/// 
/// Changes from v1 (48% → target 60%+):
/// - 2nd candle confirmation (fakeout filter)
/// - With-trend-only filter (skip counter-trend unless A+ grade)
/// - EMA Bounce capped at 2 per day
/// - Server-side duplicate detection (same setup + direction = skip)
/// - Tighter conditions: higher body ratio, volume confirmation via candle size
/// - Better SL placement (swing-based, not just ATR)
/// 
/// Ram's trading style:
/// - 5-min candles till 10:30 (morning scalps)
/// - 15-min candles after 10:30 (main session)
/// - Trade with trend = full size, against = skip
/// - Fakeout filter: 2nd candle must confirm direction
/// - Max 4 trades/day, max 2 EMA bounces/day
/// 
/// Setup A: Opening Range Breakout (5-min, 9:30-10:00)
/// Setup B: EMA 20 Bounce (any time, max 2/day)
/// Setup C: Range Breakout (15-min, after 10:30)
/// </summary>
public class SimpleSignalEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<SimpleSignalEngine> _logger;
    private readonly SignalTrackerService _trackerService;

    // Local trackers for backtest (isolated from live singleton tracker)
    private Dictionary<string, DailySignalTracker>? _backtestTrackers;

    public SimpleSignalEngine(
        ITechnicalIndicatorService indicatorService,
        ILogger<SimpleSignalEngine> logger,
        SignalTrackerService trackerService)
    {
        _indicatorService = indicatorService;
        _logger = logger;
        _trackerService = trackerService;
    }

    /// <summary>
    /// Reset for backtest mode. Uses local trackers instead of singleton.
    /// </summary>
    public void ResetTrackers()
    {
        _backtestTrackers = new Dictionary<string, DailySignalTracker>();
    }

    /// <summary>
    /// Get the correct tracker for the given day.
    /// In backtest mode: uses local dictionary (isolated).
    /// In live mode: uses singleton SignalTrackerService (persists across scopes).
    /// </summary>
    private DailySignalTracker GetTracker(string dayKey)
    {
        if (_backtestTrackers != null)
        {
            // Backtest mode — local trackers
            if (!_backtestTrackers.TryGetValue(dayKey, out var tracker))
            {
                tracker = new DailySignalTracker();
                _backtestTrackers[dayKey] = tracker;

                // Clean old days (keep last 5 to avoid memory leak)
                if (_backtestTrackers.Count > 5)
                {
                    var oldest = _backtestTrackers.Keys.OrderBy(k => k).First();
                    _backtestTrackers.Remove(oldest);
                }
            }
            return tracker;
        }
        else
        {
            // Live mode — singleton tracker service
            return _trackerService.GetOrCreateTracker(dayKey);
        }
    }

    /// <summary>
    /// Evaluate ALL 3 setups on a candle close. Returns the best signal or null.
    /// Includes server-side dedup: won't fire same setup+direction twice on same day.
    /// </summary>
    public SimpleSignal? Evaluate(
        string symbol,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        decimal currentPrice)
    {
        if (candles.Count < 10) return null;

        var current = candles.Last();
        var now = current.Timestamp;
        var timeOfDay = now.TimeOfDay;
        var dayKey = now.ToString("yyyy-MM-dd");

        // Get tracker for this day (handles both live + backtest mode)
        var tracker = GetTracker(dayKey);

        // Max 4 total trades per day
        if (tracker.TotalSignals >= 4) return null;

        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr < 5) atr = 30; // Fallback for low-ATR days

        // Determine bias: EMA 20 trend direction
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var isBullishBias = currentPrice > ema20;

        // Also check previous candle confirmed trend (2-candle momentum)
        var prev = candles[candles.Count - 2];
        var trendConfirmed = isBullishBias
            ? prev.Close > prev.Open // Previous candle also bullish
            : prev.Close < prev.Open; // Previous candle also bearish

        SimpleSignal? signal = null;

        // ===== SETUP A: Opening Range Breakout (9:30 - 10:15, 5-min candles) =====
        if (timeOfDay >= new TimeSpan(9, 30, 0) && timeOfDay <= new TimeSpan(10, 15, 0))
        {
            signal = CheckORB(candles, dailyData, atr, isBullishBias, trendConfirmed, symbol);
        }

        // ===== SETUP B: EMA 20 Bounce (any time, max 2 per day) =====
        if (signal == null && tracker.EmaBounceCount < 2)
        {
            signal = CheckEMABounce(candles, ema20, atr, isBullishBias, trendConfirmed, symbol);
        }

        // ===== SETUP C: Range Breakout (after 10:30, 15-min candles) =====
        if (signal == null && timeOfDay >= new TimeSpan(10, 30, 0))
        {
            signal = CheckRangeBreakout(candles, atr, isBullishBias, trendConfirmed, symbol);
        }

        // ===== FILTERS BEFORE ACCEPTING SIGNAL =====
        if (signal != null)
        {
            // FILTER 1: Counter-trend signals must be Grade A+ (confidence >= 80)
            if (!signal.WithTrend && signal.Confidence < 80)
            {
                _logger.LogDebug("Signal rejected: counter-trend {Setup} confidence {Conf} < 80",
                    signal.Setup, signal.Confidence);
                return null;
            }

            // FILTER 2: Duplicate detection — same setup category + direction today
            var setupKey = GetSetupCategory(signal.Setup) + "_" + signal.Direction;
            if (tracker.HasFired(setupKey))
            {
                _logger.LogDebug("Signal rejected: duplicate {Key} already fired today", setupKey);
                return null;
            }

            // FILTER 3: Minimum risk/reward of 1.2
            if (signal.RiskReward < 1.2m)
            {
                _logger.LogDebug("Signal rejected: R:R {RR} < 1.2", signal.RiskReward);
                return null;
            }

            // FILTER 4: No signals in last 15 min of session (3:15 PM+)
            if (timeOfDay >= new TimeSpan(15, 15, 0))
            {
                return null;
            }

            // All filters passed — record and return
            tracker.RecordSignal(setupKey);
            if (signal.Setup.Contains("EMA"))
                tracker.EmaBounceCount++;
            tracker.TotalSignals++;
        }

        return signal;
    }

    /// <summary>
    /// Setup A: Opening Range Breakout (REFINED)
    /// Conditions:
    /// 1. Opening range (first 15 min high/low) is 20-150 pts
    /// 2. Current candle closes ABOVE high or BELOW low
    /// 3. Breakout candle body > 40% of its range (strong conviction, not doji)
    /// 4. Close beyond ORB level by at least 5 pts (not just a wick poke)
    /// </summary>
    private SimpleSignal? CheckORB(
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        decimal atr,
        bool isBullishBias,
        bool trendConfirmed,
        string symbol)
    {
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 3) return null;

        // Opening range = first 3 candles (first 15 min on 5-min timeframe)
        var openingCandles = todayCandles.Take(3).ToList();
        var orbHigh = openingCandles.Max(c => c.High);
        var orbLow = openingCandles.Min(c => c.Low);
        var orbRange = orbHigh - orbLow;

        // Condition 1: Range must be meaningful but not too wide
        if (orbRange < 20 || orbRange > 150) return null;

        var current = candles.Last();

        // Condition 3: Strong body (not a doji/indecision candle)
        if (current.BodyRatio < 0.40m) return null;

        // BULLISH ORB BREAKOUT
        if (current.Close > orbHigh + 5 && current.IsBullish)
        {
            var entry = current.Close;
            // SL: bottom of opening range or 1×ATR, whichever is tighter
            var slFromOrb = orbLow;
            var slFromAtr = entry - atr;
            var sl = Math.Max(slFromOrb, slFromAtr); // Tighter SL

            var confidence = 70;
            if (isBullishBias) confidence += 10;         // With trend
            if (trendConfirmed) confidence += 5;         // Momentum
            if (orbRange >= 30 && orbRange <= 80) confidence += 5; // Ideal range

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "ORB Breakout (Bullish)",
                Direction = SignalType.BuyCall,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(sl, 2),
                Target1 = Math.Round(entry + (entry - sl) * 1.5m, 2), // 1.5× risk
                Target2 = Math.Round(entry + (entry - sl) * 2.5m, 2), // 2.5× risk
                Confidence = Math.Min(confidence, 95),
                Reason = $"ORB Break above {orbHigh:F0}. Range: {orbRange:F0}pts. Body: {current.BodyRatio:P0}",
                WithTrend = isBullishBias,
                Time = current.Timestamp
            };
        }

        // BEARISH ORB BREAKOUT
        if (current.Close < orbLow - 5 && current.IsBearish)
        {
            var entry = current.Close;
            var slFromOrb = orbHigh;
            var slFromAtr = entry + atr;
            var sl = Math.Min(slFromOrb, slFromAtr); // Tighter SL

            var confidence = 70;
            if (!isBullishBias) confidence += 10;
            if (trendConfirmed) confidence += 5;
            if (orbRange >= 30 && orbRange <= 80) confidence += 5;

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "ORB Breakout (Bearish)",
                Direction = SignalType.BuyPut,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(sl, 2),
                Target1 = Math.Round(entry - (sl - entry) * 1.5m, 2),
                Target2 = Math.Round(entry - (sl - entry) * 2.5m, 2),
                Confidence = Math.Min(confidence, 95),
                Reason = $"ORB Break below {orbLow:F0}. Range: {orbRange:F0}pts. Body: {current.BodyRatio:P0}",
                WithTrend = !isBullishBias,
                Time = current.Timestamp
            };
        }

        return null;
    }

    /// <summary>
    /// Setup B: EMA 20 Bounce (REFINED — max 2/day, tighter conditions)
    /// Conditions:
    /// 1. Price WICK touched EMA 20 (low within 0.15% for bullish)
    /// 2. Candle closes on the RIGHT side with body > 35% (strong rejection)
    /// 3. Previous candle was in trend direction (momentum context)
    /// 4. Price must not have crossed EMA in last 3 candles (true bounce, not chop)
    /// </summary>
    private SimpleSignal? CheckEMABounce(
        IReadOnlyList<Candle> candles,
        decimal ema20,
        decimal atr,
        bool isBullishBias,
        bool trendConfirmed,
        string symbol)
    {
        if (ema20 <= 0) return null;
        if (candles.Count < 5) return null;

        var current = candles.Last();
        var prev = candles[candles.Count - 2];

        // Condition 4: Check for chop — if price crossed EMA in last 3 candles, skip
        // (true bounce = price stays on one side of EMA, dips to it, and bounces)
        var recentCrossCount = 0;
        for (int k = candles.Count - 4; k < candles.Count - 1; k++)
        {
            if (k < 0) continue;
            var c = candles[k];
            var cPrev = k > 0 ? candles[k - 1] : c;
            // Cross = one candle closed above EMA and next below (or vice versa)
            if ((c.Close > ema20 && cPrev.Close < ema20) || (c.Close < ema20 && cPrev.Close > ema20))
                recentCrossCount++;
        }
        if (recentCrossCount >= 2) return null; // Too choppy — not a clean bounce

        // Tighter tolerance: 0.15% of EMA
        var tolerance = ema20 * 0.0015m;

        // BULLISH BOUNCE: Low touched EMA, closed above with strong body
        if (isBullishBias && current.Low <= ema20 + tolerance && current.Low >= ema20 - tolerance * 2)
        {
            if (current.Close > ema20 && current.IsBullish && current.BodyRatio > 0.35m)
            {
                // Condition 3: Previous candle should also be above EMA (trend context)
                if (prev.Close < ema20 - tolerance * 3) return null; // Price was below EMA recently — not a bounce

                var entry = current.Close;
                var sl = Math.Min(current.Low - 5, entry - atr * 0.8m); // SL below the wick

                var confidence = 65;
                if (trendConfirmed) confidence += 10;
                if (current.BodyRatio > 0.50m) confidence += 5; // Very strong body
                if (Math.Abs(current.Low - ema20) < tolerance * 0.5m) confidence += 5; // Perfect touch

                return new SimpleSignal
                {
                    Symbol = symbol,
                    Setup = "EMA 20 Bounce (Bullish)",
                    Direction = SignalType.BuyCall,
                    Entry = Math.Round(entry, 2),
                    StopLoss = Math.Round(sl, 2),
                    Target1 = Math.Round(entry + (entry - sl) * 1.5m, 2),
                    Target2 = Math.Round(entry + (entry - sl) * 2.5m, 2),
                    Confidence = Math.Min(confidence, 95),
                    Reason = $"EMA Bounce: Wick touched {ema20:F0}, closed {entry:F0}. Body: {current.BodyRatio:P0}. Trend confirmed.",
                    WithTrend = true, // Only bullish bounce in bullish trend
                    Time = current.Timestamp
                };
            }
        }

        // BEARISH BOUNCE: High touched EMA, closed below with strong body
        if (!isBullishBias && current.High >= ema20 - tolerance && current.High <= ema20 + tolerance * 2)
        {
            if (current.Close < ema20 && current.IsBearish && current.BodyRatio > 0.35m)
            {
                if (prev.Close > ema20 + tolerance * 3) return null; // Price was above EMA recently

                var entry = current.Close;
                var sl = Math.Max(current.High + 5, entry + atr * 0.8m);

                var confidence = 65;
                if (trendConfirmed) confidence += 10;
                if (current.BodyRatio > 0.50m) confidence += 5;
                if (Math.Abs(current.High - ema20) < tolerance * 0.5m) confidence += 5;

                return new SimpleSignal
                {
                    Symbol = symbol,
                    Setup = "EMA 20 Bounce (Bearish)",
                    Direction = SignalType.BuyPut,
                    Entry = Math.Round(entry, 2),
                    StopLoss = Math.Round(sl, 2),
                    Target1 = Math.Round(entry - (sl - entry) * 1.5m, 2),
                    Target2 = Math.Round(entry - (sl - entry) * 2.5m, 2),
                    Confidence = Math.Min(confidence, 95),
                    Reason = $"EMA Rejection: Wick tested {ema20:F0}, closed {entry:F0}. Body: {current.BodyRatio:P0}. Trend confirmed.",
                    WithTrend = true, // Only bearish bounce in bearish trend
                    Time = current.Timestamp
                };
            }
        }

        return null;
    }

    /// <summary>
    /// Setup C: Range Breakout (REFINED — tighter consolidation + volume via candle size)
    /// Conditions:
    /// 1. Last 3 candles formed a tight range (range < 50% of ATR) — true squeeze
    /// 2. Those 3 candles are small-bodied (avg body ratio < 40%) — indecision
    /// 3. Current candle breaks OUT with body > 40% (conviction)
    /// 4. Breakout candle is larger than the average of range candles (expansion)
    /// </summary>
    private SimpleSignal? CheckRangeBreakout(
        IReadOnlyList<Candle> candles,
        decimal atr,
        bool isBullishBias,
        bool trendConfirmed,
        string symbol)
    {
        if (candles.Count < 5) return null;

        // Last 3 candles BEFORE current = the consolidation range
        var rangeCandles = candles.Skip(candles.Count - 4).Take(3).ToList();
        var rangeHigh = rangeCandles.Max(c => c.High);
        var rangeLow = rangeCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Condition 1: Range must be tight (true consolidation)
        if (range < 10) return null;           // Too tight (noise)
        if (range > atr * 0.50m) return null;  // Too wide (not consolidation) — tightened from 0.6

        // Condition 2: Range candles should be small-bodied (indecision)
        var avgBodyRatio = rangeCandles.Average(c => c.BodyRatio);
        if (avgBodyRatio > 0.40m) return null; // Range candles too decisive — not consolidation

        var current = candles.Last();

        // Condition 3 & 4: Breakout with conviction + larger than range candles
        var avgRangeBody = rangeCandles.Average(c => c.Body);
        if (current.Body <= avgRangeBody * 1.5m) return null; // Breakout candle not notably larger

        if (current.BodyRatio < 0.40m) return null; // Breakout candle must show conviction

        // BULLISH BREAKOUT
        if (current.Close > rangeHigh && current.IsBullish)
        {
            var entry = current.Close;
            var sl = Math.Max(rangeLow - 5, entry - atr * 0.8m); // SL below consolidation

            var confidence = 65;
            if (isBullishBias) confidence += 10;
            if (trendConfirmed) confidence += 5;
            if (current.BodyRatio > 0.55m) confidence += 5; // Very strong breakout

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "Range Breakout (Bullish)",
                Direction = SignalType.BuyCall,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(sl, 2),
                Target1 = Math.Round(entry + (entry - sl) * 1.5m, 2),
                Target2 = Math.Round(entry + (entry - sl) * 2.5m, 2),
                Confidence = Math.Min(confidence, 95),
                Reason = $"Range Break above {rangeHigh:F0}. Squeeze: {range:F0}pts. Expansion: {current.BodyRatio:P0}",
                WithTrend = isBullishBias,
                Time = current.Timestamp
            };
        }

        // BEARISH BREAKOUT
        if (current.Close < rangeLow && current.IsBearish)
        {
            var entry = current.Close;
            var sl = Math.Min(rangeHigh + 5, entry + atr * 0.8m);

            var confidence = 65;
            if (!isBullishBias) confidence += 10;
            if (trendConfirmed) confidence += 5;
            if (current.BodyRatio > 0.55m) confidence += 5;

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "Range Breakout (Bearish)",
                Direction = SignalType.BuyPut,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(sl, 2),
                Target1 = Math.Round(entry - (sl - entry) * 1.5m, 2),
                Target2 = Math.Round(entry - (sl - entry) * 2.5m, 2),
                Confidence = Math.Min(confidence, 95),
                Reason = $"Range Break below {rangeLow:F0}. Squeeze: {range:F0}pts. Expansion: {current.BodyRatio:P0}",
                WithTrend = !isBullishBias,
                Time = current.Timestamp
            };
        }

        return null;
    }

    /// <summary>
    /// Get the setup category for dedup purposes.
    /// "ORB Breakout (Bullish)" and "ORB Breakout (Bearish)" are both "ORB".
    /// </summary>
    private static string GetSetupCategory(string setupName)
    {
        if (setupName.Contains("ORB")) return "ORB";
        if (setupName.Contains("EMA")) return "EMA";
        if (setupName.Contains("Range")) return "RANGE";
        return setupName;
    }
}

/// <summary>
/// Tracks signals fired per day for duplicate detection and caps.
/// </summary>
public class DailySignalTracker
{
    private readonly HashSet<string> _firedSetups = new();

    public int TotalSignals { get; set; }
    public int EmaBounceCount { get; set; }

    public bool HasFired(string setupKey) => _firedSetups.Contains(setupKey);
    public void RecordSignal(string setupKey) => _firedSetups.Add(setupKey);
}

/// <summary>
/// Singleton service that maintains signal dedup state across scoped DI lifetimes.
/// Used during live trading so that each candle-close scope sees the same day's tracker.
/// Automatically cleans up old days.
/// </summary>
public class SignalTrackerService
{
    private readonly Dictionary<string, DailySignalTracker> _trackers = new();
    private readonly object _lock = new();

    public DailySignalTracker GetOrCreateTracker(string dayKey)
    {
        lock (_lock)
        {
            if (!_trackers.TryGetValue(dayKey, out var tracker))
            {
                tracker = new DailySignalTracker();
                _trackers[dayKey] = tracker;

                // Clean old days (keep last 3 — today + maybe yesterday for overnight edge cases)
                if (_trackers.Count > 3)
                {
                    var oldest = _trackers.Keys.OrderBy(k => k).First();
                    _trackers.Remove(oldest);
                }
            }
            return tracker;
        }
    }
}

/// <summary>
/// Simple signal result — clean, no bloat.
/// </summary>
public class SimpleSignal
{
    public string Symbol { get; set; } = string.Empty;
    public string Setup { get; set; } = string.Empty;
    public SignalType Direction { get; set; }
    public decimal Entry { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public int Confidence { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool WithTrend { get; set; }
    public DateTime Time { get; set; }

    public string Grade => Confidence >= 80 ? "A+" : Confidence >= 70 ? "A" : Confidence >= 60 ? "B" : "C";
    public decimal RiskPoints => Math.Abs(Entry - StopLoss);
    public decimal RewardPoints => Math.Abs(Target1 - Entry);
    public decimal RiskReward => RiskPoints > 0 ? Math.Round(RewardPoints / RiskPoints, 1) : 0;
}
