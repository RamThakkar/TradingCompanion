using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// SPEC-BASED Signal Engine — Replaces SimpleSignalEngine.
/// 
/// Architecture:
/// 1. Stage 0 (DayClassification) — gates which setups can fire
/// 2. Stage 5A (CompressionDetection) — detects compression on every candle
/// 3. Setup 5 (Compression Breakout) — primary setup, fires when compression breaks
/// 4. Setup 1 (ORB) — secondary setup, only on Trend/Volatile-Event days
/// 
/// Rules from spec:
/// - Max 3 trades/day per symbol
/// - 15-min cooldown after trade close
/// - No signals after 3:15 PM
/// - No signals in dead zone (10:45-12:45) unless volume override
/// - Minimum R:R 1:2 before entry
/// - Confirmation candle required (next candle continues direction, ≤30% giveback)
/// </summary>
public class SpecSignalEngine
{
    private readonly CompressionDetectionEngine _compressionEngine;
    private readonly DayClassificationEngine _dayClassEngine;
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly SignalTrackerService _trackerService;
    private readonly ILogger<SpecSignalEngine> _logger;

    // Per-symbol compression state (persists across candle closes via singleton)
    private Dictionary<string, CompressionState> _compressionStates => _trackerService.CompressionStates;

    // Per-symbol day classification (set once per day via singleton)
    private Dictionary<string, DayClassification> _dayClassifications => _trackerService.DayClassifications;

    public SpecSignalEngine(
        CompressionDetectionEngine compressionEngine,
        DayClassificationEngine dayClassEngine,
        ITechnicalIndicatorService indicatorService,
        SignalTrackerService trackerService,
        ILogger<SpecSignalEngine> logger)
    {
        _compressionEngine = compressionEngine;
        _dayClassEngine = dayClassEngine;
        _indicatorService = indicatorService;
        _trackerService = trackerService;
        _logger = logger;
    }

    /// <summary>
    /// Main evaluation — called on every 5-min candle close.
    /// Returns a signal if conditions are met, null otherwise.
    /// </summary>
    public SpecSignalResult? Evaluate(
        string symbol,
        IReadOnlyList<Candle> candles5Min,
        IReadOnlyList<Candle> historicalCandles,
        DailyData dailyData,
        decimal currentVix,
        decimal previousVix,
        bool isExpiryDay)
    {
        if (candles5Min.Count < 24) return null;

        var current = candles5Min.Last();
        var now = current.Timestamp;
        var timeOfDay = now.TimeOfDay;
        var dayKey = $"{symbol}_{now:yyyy-MM-dd}";

        // === STAGE 7: Trade limits ===
        var tracker = _trackerService.GetOrCreateTracker(dayKey);
        if (tracker.TotalSignals >= 3) return null;
        if (tracker.IsInCooldown(now)) return null;

        // === STAGE 9B: Time-based blocks ===
        if (timeOfDay < new TimeSpan(9, 20, 0)) return null;  // Too early
        if (timeOfDay >= new TimeSpan(15, 15, 0)) return null; // Too late

        // Dead zone (10:45-12:45) — block unless volume override
        var isDeadZone = timeOfDay >= new TimeSpan(10, 45, 0) && timeOfDay <= new TimeSpan(12, 45, 0);
        if (isDeadZone)
        {
            // Only allow if current candle volume ≥ 1.5× average
            var avgVolume = candles5Min.TakeLast(20).Average(c => c.Volume);
            if (avgVolume <= 0 || current.Volume < avgVolume * 1.5m)
                return null;
        }

        // === STAGE 0: Day Classification (run once after first 30 min) ===
        if (!_dayClassifications.ContainsKey(dayKey) && timeOfDay >= new TimeSpan(9, 45, 0))
        {
            var classification = _dayClassEngine.Classify(
                symbol, candles5Min.ToList(), historicalCandles.ToList(),
                dailyData, currentVix, previousVix, isExpiryDay);

            _dayClassifications[dayKey] = classification;
            _logger.LogInformation("Day classified: {Symbol} = {Type} ({Confidence}%)",
                symbol, classification.DayType, classification.Confidence);

            // Clean old days
            var oldKeys = _dayClassifications.Keys.Where(k => !k.EndsWith(now.ToString("yyyy-MM-dd"))).ToList();
            foreach (var k in oldKeys) _dayClassifications.Remove(k);
        }

        var dayClass = _dayClassifications.GetValueOrDefault(dayKey);

        // === STAGE 5A: Compression Detection (every candle close) ===
        var compressionState = _compressionEngine.Detect(symbol, candles5Min);
        _compressionStates[symbol] = compressionState;

        // === SETUP 5: Compression Breakout (primary — works on ALL day types) ===
        if (!tracker.IsSetupDisabled("COMPRESSION"))
        {
            var setup5Signal = EvaluateSetup5(symbol, candles5Min, compressionState, dailyData, dayClass, timeOfDay);
            if (setup5Signal != null)
            {
                tracker.TotalSignals++;
                tracker.RecordSignal("COMPRESSION_" + setup5Signal.Direction);
                return setup5Signal;
            }
        }

        // === SETUP 1: ORB (secondary — only Trend/Volatile-Event days) ===
        if (dayClass != null && dayClass.AllowsBreakoutSetups && !tracker.IsSetupDisabled("ORB"))
        {
            if (timeOfDay >= new TimeSpan(9, 20, 0) && timeOfDay <= new TimeSpan(10, 30, 0))
            {
                var orbSignal = EvaluateSetup1ORB(symbol, candles5Min, dailyData, dayClass, timeOfDay);
                if (orbSignal != null)
                {
                    tracker.TotalSignals++;
                    tracker.RecordSignal("ORB_" + orbSignal.Direction);
                    return orbSignal;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Setup 5 — Range Compression Breakout
    /// Primary money-making setup. Works on all day types.
    /// </summary>
    private SpecSignalResult? EvaluateSetup5(
        string symbol,
        IReadOnlyList<Candle> candles,
        CompressionState compression,
        DailyData dailyData,
        DayClassification? dayClass,
        TimeSpan timeOfDay)
    {
        if (!compression.IsArmed) return null;

        // Need at least 2 candles after compression detection for trigger + confirmation
        if (candles.Count < 2) return null;

        var triggerCandle = candles[candles.Count - 2]; // Previous candle = potential trigger
        var confirmCandle = candles.Last();             // Current candle = confirmation

        var currentAtr = _indicatorService.CalculateATR(candles, 14);
        if (currentAtr <= 0) return null;

        // Check breakout with confirmation
        var signal = _compressionEngine.CheckBreakout(compression, triggerCandle, confirmCandle, currentAtr);
        if (signal == null) return null;

        // === STAGE 9F: Minimum R:R 1:2 ===
        if (signal.RiskReward < 2.0m)
        {
            _logger.LogDebug("Setup5 rejected: R:R {RR} < 2.0", signal.RiskReward);
            return null;
        }

        // === Build signal result ===
        var direction = signal.Direction == "BuyCall" ? SignalType.BuyCall : SignalType.BuyPut;
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (direction == SignalType.BuyCall && confirmCandle.Close > ema20)
                     || (direction == SignalType.BuyPut && confirmCandle.Close < ema20);

        return new SpecSignalResult
        {
            Symbol = symbol,
            Setup = "Compression Breakout",
            Direction = direction,
            Entry = signal.Entry,
            StopLoss = signal.StopLoss,
            Target1 = signal.Target1,
            Target2 = signal.Target2,
            WithTrend = withTrend,
            VolumeConfirmed = signal.VolumeConfirmed,
            ConfirmationPassed = signal.ConfirmationPassed,
            CompressionMinutes = signal.CompressionDurationMinutes,
            RangeWidth = signal.RangeWidth,
            DayType = dayClass?.DayType.ToString() ?? "Unknown",
            Time = confirmCandle.Timestamp,
            Reason = $"Compression break {(direction == SignalType.BuyCall ? "above" : "below")} " +
                     $"{(direction == SignalType.BuyCall ? compression.RangeHigh : compression.RangeLow):F0}. " +
                     $"Range: {compression.RangeWidth:F0}pts. " +
                     $"ATR ratio: {compression.AtrContraction:F2}. " +
                     $"Touches: {compression.TouchesHigh}H/{compression.TouchesLow}L."
        };
    }

    /// <summary>
    /// Setup 1 — Opening Range Breakout (spec version)
    /// Only fires on Trend Day or Volatile-Event Day.
    /// Requires volume confirmation + confirmation candle.
    /// </summary>
    private SpecSignalResult? EvaluateSetup1ORB(
        string symbol,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        DayClassification dayClass,
        TimeSpan timeOfDay)
    {
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 4) return null; // Need ORB (3 candles) + at least 1 trigger

        // ORB = first 3 candles (first 15 min on 5-min)
        var orbCandles = todayCandles.Take(3).ToList();
        var orbHigh = orbCandles.Max(c => c.High);
        var orbLow = orbCandles.Min(c => c.Low);
        var orbRange = orbHigh - orbLow;

        var atr = dailyData.ATR14 > 0 ? dailyData.ATR14 : 200;

        // Condition 3: Range ≥ 0.3×ATR
        if (orbRange < atr * 0.3m) return null;

        // The trigger candle = second-to-last, confirmation = last
        if (todayCandles.Count < 5) return null;
        var triggerCandle = todayCandles[todayCandles.Count - 2];
        var confirmCandle = todayCandles.Last();

        // Condition 4: Trigger closes beyond range
        bool breakAbove = triggerCandle.Close > orbHigh;
        bool breakBelow = triggerCandle.Close < orbLow;
        if (!breakAbove && !breakBelow) return null;

        // Condition 5: Trigger volume ≥ 1.5× average of prior 10 candles
        var priorCandles = todayCandles.Skip(3).Take(Math.Max(1, todayCandles.Count - 5)).ToList();
        var avgVolume = priorCandles.Count > 0 ? priorCandles.Average(c => c.Volume) : 0;
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.5m;

        // Condition 6: Confirmation candle doesn't close back inside range
        if (breakAbove && confirmCandle.Close <= orbHigh) return null;
        if (breakBelow && confirmCandle.Close >= orbLow) return null;

        // Condition 7: Confirmation gives back ≤ 30%
        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (breakAbove)
        {
            var giveback = triggerCandle.Close - confirmCandle.Low;
            if (triggerRange > 0 && giveback / triggerRange > 0.30m) return null;
        }
        else
        {
            var giveback = confirmCandle.High - triggerCandle.Close;
            if (triggerRange > 0 && giveback / triggerRange > 0.30m) return null;
        }

        // Condition 8: Direction agrees with trend bias
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        bool withTrend = (breakAbove && confirmCandle.Close > ema20)
                      || (breakBelow && confirmCandle.Close < ema20);

        // Build signal
        var direction = breakAbove ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = breakAbove ? (orbHigh + orbLow) / 2 : (orbHigh + orbLow) / 2; // Midpoint of OR
        var target1 = breakAbove ? entry + orbRange : entry - orbRange; // 1× range

        var riskPts = Math.Abs(entry - sl);
        var rewardPts = Math.Abs(target1 - entry);
        if (riskPts <= 0 || rewardPts / riskPts < 2.0m) return null; // Min R:R 1:2

        return new SpecSignalResult
        {
            Symbol = symbol,
            Setup = "ORB Breakout",
            Direction = direction,
            Entry = Math.Round(entry, 2),
            StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(breakAbove ? entry + orbRange * 2 : entry - orbRange * 2, 2),
            WithTrend = withTrend,
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(),
            Time = confirmCandle.Timestamp,
            Reason = $"ORB Break {(breakAbove ? "above" : "below")} {(breakAbove ? orbHigh : orbLow):F0}. " +
                     $"Range: {orbRange:F0}pts ({orbRange / atr:F1}×ATR). " +
                     $"Vol confirmed: {volumeConfirmed}. Day: {dayClass.DayType}."
        };
    }

    /// <summary>Get current compression state for a symbol (for dashboard display).</summary>
    public CompressionState? GetCompressionState(string symbol) =>
        _compressionStates.GetValueOrDefault(symbol);

    /// <summary>Get current day classification for a symbol.</summary>
    public DayClassification? GetDayClassification(string symbol, DateTime date)
    {
        var key = $"{symbol}_{date:yyyy-MM-dd}";
        return _dayClassifications.GetValueOrDefault(key);
    }
}

/// <summary>Signal result from the spec-based engine.</summary>
public class SpecSignalResult
{
    public string Symbol { get; set; } = string.Empty;
    public string Setup { get; set; } = string.Empty;
    public SignalType Direction { get; set; }
    public decimal Entry { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public bool WithTrend { get; set; }
    public bool VolumeConfirmed { get; set; }
    public bool ConfirmationPassed { get; set; }
    public int CompressionMinutes { get; set; }
    public decimal RangeWidth { get; set; }
    public string DayType { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime Time { get; set; }

    public decimal RiskPoints => Math.Abs(Entry - StopLoss);
    public decimal RewardPoints => Math.Abs(Target1 - Entry);
    public decimal RiskReward => RiskPoints > 0 ? Math.Round(RewardPoints / RiskPoints, 1) : 0;
    public string Grade => VolumeConfirmed && ConfirmationPassed && WithTrend ? "A+" :
                           ConfirmationPassed && WithTrend ? "A" :
                           ConfirmationPassed ? "B" : "C";
}
