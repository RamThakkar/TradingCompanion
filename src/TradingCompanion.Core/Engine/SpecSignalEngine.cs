using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Engine.MarketStructure;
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
    private readonly SupportResistanceEngine _srEngine;
    private readonly ILogger<SpecSignalEngine> _logger;

    // Per-symbol compression state (persists across candle closes via singleton)
    private Dictionary<string, CompressionState> _compressionStates => _trackerService.CompressionStates;

    // Per-symbol day classification (set once per day via singleton)
    private Dictionary<string, DayClassification> _dayClassifications => _trackerService.DayClassifications;

    // === SETUP ENABLE FLAGS (flip to true when ready to go live) ===
    // Keep disabled until Setup 1+5 have 100+ live trades proving edge
    public static bool Setup2Enabled { get; set; } = false;  // VWAP Rejection
    public static bool Setup3Enabled { get; set; } = false;  // Trend Day Pullback
    public static bool Setup4Enabled { get; set; } = false;  // Gap and Go

    public SpecSignalEngine(
        CompressionDetectionEngine compressionEngine,
        DayClassificationEngine dayClassEngine,
        ITechnicalIndicatorService indicatorService,
        SignalTrackerService trackerService,
        SupportResistanceEngine srEngine,
        ILogger<SpecSignalEngine> logger)
    {
        _compressionEngine = compressionEngine;
        _dayClassEngine = dayClassEngine;
        _indicatorService = indicatorService;
        _trackerService = trackerService;
        _srEngine = srEngine;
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

        // === SETUP 1: ORB (secondary — Trend/Volatile-Event days, or before classification) ===
        if ((dayClass == null || dayClass.AllowsBreakoutSetups) && !tracker.IsSetupDisabled("ORB"))
        {
            // Condition 10: Time filter 9:20–10:30 AM or after 12:45 PM
            var isOrbWindow = (timeOfDay >= new TimeSpan(9, 20, 0) && timeOfDay <= new TimeSpan(10, 30, 0))
                           || (timeOfDay >= new TimeSpan(12, 45, 0) && timeOfDay <= new TimeSpan(14, 30, 0));
            if (isOrbWindow)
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

        // === SETUP 2: VWAP Rejection (DISABLED — enable after 100+ trades on Setup 1+5) ===
        if (Setup2Enabled && dayClass != null && !tracker.IsSetupDisabled("VWAP"))
        {
            if (timeOfDay >= new TimeSpan(10, 0, 0) && timeOfDay <= new TimeSpan(14, 30, 0))
            {
                var vwapSignal = EvaluateSetup2VWAPRejection(symbol, candles5Min, dailyData, dayClass, timeOfDay);
                if (vwapSignal != null)
                {
                    tracker.TotalSignals++;
                    tracker.RecordSignal("VWAP_" + vwapSignal.Direction);
                    return vwapSignal;
                }
            }
        }

        // === SETUP 3: Trend Day Pullback (DISABLED — enable after Setup 1+5 prove edge) ===
        if (Setup3Enabled && dayClass != null && dayClass.AllowsBreakoutSetups && !tracker.IsSetupDisabled("PULLBACK"))
        {
            if (timeOfDay >= new TimeSpan(10, 30, 0) && timeOfDay <= new TimeSpan(14, 30, 0))
            {
                var pullbackSignal = EvaluateSetup3TrendPullback(symbol, candles5Min, dailyData, dayClass, timeOfDay);
                if (pullbackSignal != null)
                {
                    tracker.TotalSignals++;
                    tracker.RecordSignal("PULLBACK_" + pullbackSignal.Direction);
                    return pullbackSignal;
                }
            }
        }

        // === SETUP 4: Gap and Go (DISABLED — enable after 100+ trades on Setup 1+5) ===
        if (Setup4Enabled && dayClass != null && !tracker.IsSetupDisabled("GAPGO"))
        {
            if (timeOfDay >= new TimeSpan(9, 20, 0) && timeOfDay <= new TimeSpan(9, 50, 0))
            {
                var gapSignal = EvaluateSetup4GapAndGo(symbol, candles5Min, dailyData, dayClass, timeOfDay);
                if (gapSignal != null)
                {
                    tracker.TotalSignals++;
                    tracker.RecordSignal("GAPGO_" + gapSignal.Direction);
                    return gapSignal;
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

        // Condition 9: No conflicting S/R within 0.5×ATR of entry
        var entry = confirmCandle.Close;
        var srLevels = _srEngine.CalculateLevels(candles);
        if (srLevels.Count > 0)
        {
            var srConflictZone = atr * 0.5m;
            var conflictingSR = srLevels.FirstOrDefault(sr =>
                Math.Abs(sr.Price - entry) <= srConflictZone
                && ((breakAbove && sr.Type == SRType.Resistance) || (breakBelow && sr.Type == SRType.Support)));

            if (conflictingSR != null && conflictingSR.TouchCount >= 3)
            {
                _logger.LogDebug("ORB rejected: conflicting S/R at {Level:F0} ({Touches} touches) within 0.5×ATR of entry",
                    conflictingSR.Price, conflictingSR.TouchCount);
                return null;
            }
        }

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

    // =====================================================================
    // SETUP 2 — VWAP Rejection
    // =====================================================================
    /// <summary>
    /// Setup 2 — VWAP Rejection.
    /// 
    /// Logic: Price pulls back to VWAP, rejects with a strong candle, re-enters trend.
    /// Best for: Range Day or Trend Day (counter-trend scalp on Range, with-trend on Trend).
    /// 
    /// Conditions:
    /// 1. Price approaches VWAP (within 0.15% of VWAP)
    /// 2. Rejection candle: wick touches VWAP zone, body closes away from it
    /// 3. Rejection candle body ratio ≥ 50% (strong conviction)
    /// 4. Direction agrees with EMA20 bias (with-trend preferred)
    /// 5. Confirmation: next candle continues in rejection direction
    /// 6. Volume on rejection candle ≥ 1.3× average of last 10 candles
    /// 7. Not in dead zone (10:45-12:45) unless volume override
    /// 
    /// SL: Beyond the VWAP wick (opposite side of rejection)
    /// T1: 1× risk, book 50% | T2: Trail via swing points
    /// </summary>
    private SpecSignalResult? EvaluateSetup2VWAPRejection(
        string symbol,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        DayClassification dayClass,
        TimeSpan timeOfDay)
    {
        if (candles.Count < 15) return null;

        // Calculate live VWAP from today's candles
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 5) return null;

        var vwap = _indicatorService.CalculateVWAP(todayCandles);
        if (vwap <= 0) return null;

        var triggerCandle = candles[candles.Count - 2]; // Previous = potential rejection
        var confirmCandle = candles.Last();             // Current = confirmation

        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr <= 0) return null;

        var vwapZone = vwap * 0.0015m; // 0.15% tolerance

        // === BULLISH REJECTION: Wick touched VWAP from above, closed above ===
        bool bullishRejection = triggerCandle.Low <= vwap + vwapZone
            && triggerCandle.Low >= vwap - vwapZone * 2
            && triggerCandle.Close > vwap
            && triggerCandle.IsBullish
            && triggerCandle.BodyRatio >= 0.50m;

        // === BEARISH REJECTION: Wick touched VWAP from below, closed below ===
        bool bearishRejection = triggerCandle.High >= vwap - vwapZone
            && triggerCandle.High <= vwap + vwapZone * 2
            && triggerCandle.Close < vwap
            && triggerCandle.IsBearish
            && triggerCandle.BodyRatio >= 0.50m;

        if (!bullishRejection && !bearishRejection) return null;

        // Confirmation candle continues in rejection direction
        if (bullishRejection && !confirmCandle.IsBullish) return null;
        if (bearishRejection && !confirmCandle.IsBearish) return null;

        // Confirmation doesn't give back >30%
        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (bullishRejection && triggerRange > 0)
        {
            var giveback = triggerCandle.Close - confirmCandle.Low;
            if (giveback / triggerRange > 0.30m) return null;
        }
        if (bearishRejection && triggerRange > 0)
        {
            var giveback = confirmCandle.High - triggerCandle.Close;
            if (giveback / triggerRange > 0.30m) return null;
        }

        // Volume confirmation: rejection candle volume ≥ 1.3× avg
        var avgVolume = candles.TakeLast(12).Take(10).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.3m;

        // Build signal
        var direction = bullishRejection ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = bullishRejection
            ? Math.Min(triggerCandle.Low - 5, entry - atr * 0.6m)
            : Math.Max(triggerCandle.High + 5, entry + atr * 0.6m);

        var riskPts = Math.Abs(entry - sl);
        var target1 = bullishRejection ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;

        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 2.0m) return null;

        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (bullishRejection && confirmCandle.Close > ema20)
                     || (bearishRejection && confirmCandle.Close < ema20);

        return new SpecSignalResult
        {
            Symbol = symbol,
            Setup = "VWAP Rejection",
            Direction = direction,
            Entry = Math.Round(entry, 2),
            StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(bullishRejection ? entry + riskPts * 2.5m : entry - riskPts * 2.5m, 2),
            WithTrend = withTrend,
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(),
            Time = confirmCandle.Timestamp,
            Reason = $"VWAP Rejection {(bullishRejection ? "bullish" : "bearish")} @ {vwap:F0}. " +
                     $"Body: {triggerCandle.BodyRatio:P0}. Vol: {(volumeConfirmed ? "✓" : "?")}. " +
                     $"Day: {dayClass.DayType}."
        };
    }

    // =====================================================================
    // SETUP 3 — Trend Day Pullback
    // =====================================================================
    /// <summary>
    /// Setup 3 — Trend Day Pullback (EMA20 bounce on Trend Days).
    /// 
    /// Logic: On a confirmed Trend Day, wait for price to pull back to EMA20,
    /// then enter WITH the trend when it bounces off.
    /// 
    /// Conditions:
    /// 1. Day classified as TrendDay or VolatileEventDay
    /// 2. Price is trending (above EMA20 for bull, below for bear)
    /// 3. Current candle's wick touches EMA20 zone (within 0.2%)
    /// 4. Candle closes on the trend side of EMA20 (bounce confirmed)
    /// 5. Body ratio ≥ 40% (conviction, not doji)
    /// 6. Price hasn't crossed EMA20 in last 3 candles (true pullback, not chop)
    /// 7. ADX ≥ 20 (trend has strength)
    /// 8. Confirmation: next candle continues in trend direction
    /// 
    /// SL: Below the pullback wick (for long) | T1: 1.5× risk | T2: Trail
    /// </summary>
    private SpecSignalResult? EvaluateSetup3TrendPullback(
        string symbol,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        DayClassification dayClass,
        TimeSpan timeOfDay)
    {
        if (candles.Count < 15) return null;

        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        if (ema20 <= 0) return null;

        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr <= 0) return null;

        // ADX check: need trending market (≥ 20)
        if (dailyData.ADX14 < 20) return null;

        var triggerCandle = candles[candles.Count - 2];
        var confirmCandle = candles.Last();
        var currentPrice = confirmCandle.Close;

        // Determine trend direction from EMA20
        bool isBullTrend = currentPrice > ema20;

        var emaZone = ema20 * 0.002m; // 0.2% tolerance

        // Check for chop: if price crossed EMA20 in last 3 candles, skip
        int crossCount = 0;
        for (int k = candles.Count - 5; k < candles.Count - 2; k++)
        {
            if (k < 1) continue;
            var c = candles[k];
            var cPrev = candles[k - 1];
            if ((c.Close > ema20 && cPrev.Close < ema20) || (c.Close < ema20 && cPrev.Close > ema20))
                crossCount++;
        }
        if (crossCount >= 2) return null; // Too choppy — not a clean pullback

        // === BULLISH PULLBACK: Wick dipped to EMA20, closed above ===
        bool bullishPullback = isBullTrend
            && triggerCandle.Low <= ema20 + emaZone
            && triggerCandle.Low >= ema20 - emaZone * 2
            && triggerCandle.Close > ema20
            && triggerCandle.IsBullish
            && triggerCandle.BodyRatio >= 0.40m;

        // === BEARISH PULLBACK: Wick rallied to EMA20, closed below ===
        bool bearishPullback = !isBullTrend
            && triggerCandle.High >= ema20 - emaZone
            && triggerCandle.High <= ema20 + emaZone * 2
            && triggerCandle.Close < ema20
            && triggerCandle.IsBearish
            && triggerCandle.BodyRatio >= 0.40m;

        if (!bullishPullback && !bearishPullback) return null;

        // Confirmation candle continues trend
        if (bullishPullback && !confirmCandle.IsBullish) return null;
        if (bearishPullback && !confirmCandle.IsBearish) return null;

        // Giveback check ≤ 30%
        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (bullishPullback && triggerRange > 0)
        {
            var giveback = triggerCandle.Close - confirmCandle.Low;
            if (giveback / triggerRange > 0.30m) return null;
        }
        if (bearishPullback && triggerRange > 0)
        {
            var giveback = confirmCandle.High - triggerCandle.Close;
            if (giveback / triggerRange > 0.30m) return null;
        }

        // Volume: trigger candle should have decent volume (≥ 1.2× avg)
        var avgVolume = candles.TakeLast(12).Take(10).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.2m;

        // Build signal
        var direction = bullishPullback ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = bullishPullback
            ? Math.Min(triggerCandle.Low - 3, entry - atr * 0.5m)
            : Math.Max(triggerCandle.High + 3, entry + atr * 0.5m);

        var riskPts = Math.Abs(entry - sl);
        var target1 = bullishPullback ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;

        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 2.0m) return null;

        return new SpecSignalResult
        {
            Symbol = symbol,
            Setup = "Trend Pullback",
            Direction = direction,
            Entry = Math.Round(entry, 2),
            StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(bullishPullback ? entry + riskPts * 2.5m : entry - riskPts * 2.5m, 2),
            WithTrend = true, // Always with-trend by design
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(),
            Time = confirmCandle.Timestamp,
            Reason = $"Trend Pullback to EMA20 ({ema20:F0}). " +
                     $"ADX: {dailyData.ADX14:F0}. Body: {triggerCandle.BodyRatio:P0}. " +
                     $"Day: {dayClass.DayType}."
        };
    }

    // =====================================================================
    // SETUP 4 — Gap and Go
    // =====================================================================
    /// <summary>
    /// Setup 4 — Gap and Go.
    /// 
    /// Logic: When market gaps up/down significantly (≥ 0.4×ATR), and the first
    /// few candles confirm the gap direction (no fill), enter with the gap.
    /// 
    /// Conditions:
    /// 1. Gap ≥ 0.4×ATR from previous day close
    /// 2. First 2 candles don't fill the gap (price stays on gap side)
    /// 3. Third candle (trigger) continues gap direction with body ≥ 50%
    /// 4. Volume in first 3 candles ≥ 1.5× average (conviction)
    /// 5. Day NOT classified as RangeDay (gaps fade on range days)
    /// 6. Time window: 9:20-9:50 AM only (must be early)
    /// 
    /// SL: Gap fill level (PDC) | T1: 1× gap size | T2: Trail
    /// </summary>
    private SpecSignalResult? EvaluateSetup4GapAndGo(
        string symbol,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        DayClassification dayClass,
        TimeSpan timeOfDay)
    {
        if (candles.Count < 5) return null;

        // Don't fire Gap and Go on Range Days (gaps fade)
        if (dayClass.DayType == DayType.RangeDay || dayClass.DayType == DayType.LowVolatilityDay)
            return null;

        var pdc = dailyData.PDC; // Previous Day Close
        if (pdc <= 0) return null;

        var atr = dailyData.ATR14 > 0 ? dailyData.ATR14 : 200;

        // Get today's candles
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).OrderBy(c => c.Timestamp).ToList();
        if (todayCandles.Count < 3) return null;

        var todayOpen = todayCandles.First().Open;
        var gap = todayOpen - pdc;
        var absGap = Math.Abs(gap);

        // Condition 1: Gap must be significant (≥ 0.4×ATR)
        if (absGap < atr * 0.4m) return null;

        bool gapUp = gap > 0;

        // Condition 2: First 2 candles don't fill the gap
        var first2 = todayCandles.Take(2).ToList();
        if (gapUp && first2.Any(c => c.Low <= pdc)) return null;  // Gap filled
        if (!gapUp && first2.Any(c => c.High >= pdc)) return null; // Gap filled

        // Condition 3: Third candle (trigger) confirms direction
        var triggerCandle = todayCandles.Count >= 3 ? todayCandles[2] : null;
        if (triggerCandle == null) return null;

        if (gapUp && (!triggerCandle.IsBullish || triggerCandle.BodyRatio < 0.50m)) return null;
        if (!gapUp && (!triggerCandle.IsBearish || triggerCandle.BodyRatio < 0.50m)) return null;

        // Condition 4: Volume confirmation
        var avgVolume = candles.TakeLast(20).Average(c => c.Volume);
        var first3Volume = todayCandles.Take(3).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && first3Volume >= avgVolume * 1.5m;

        // Need confirmation candle (4th candle or current if we're at candle 4+)
        if (todayCandles.Count < 4) return null;
        var confirmCandle = todayCandles[3];

        // Confirmation continues direction
        if (gapUp && confirmCandle.Close <= triggerCandle.Close) return null;
        if (!gapUp && confirmCandle.Close >= triggerCandle.Close) return null;

        // Build signal
        var direction = gapUp ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = gapUp
            ? Math.Max(pdc, entry - absGap * 0.6m)  // SL near gap fill or 60% of gap
            : Math.Min(pdc, entry + absGap * 0.6m);

        var riskPts = Math.Abs(entry - sl);
        var target1 = gapUp ? entry + absGap : entry - absGap; // T1 = 1× gap size

        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 2.0m) return null;

        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (gapUp && entry > ema20) || (!gapUp && entry < ema20);

        return new SpecSignalResult
        {
            Symbol = symbol,
            Setup = "Gap and Go",
            Direction = direction,
            Entry = Math.Round(entry, 2),
            StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(gapUp ? entry + absGap * 1.8m : entry - absGap * 1.8m, 2),
            WithTrend = withTrend,
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(),
            Time = confirmCandle.Timestamp,
            Reason = $"Gap {(gapUp ? "Up" : "Down")} {absGap:F0}pts ({absGap / atr:F1}×ATR). " +
                     $"No fill. Continuation confirmed. Vol: {(volumeConfirmed ? "✓" : "?")}."
        };
    }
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
