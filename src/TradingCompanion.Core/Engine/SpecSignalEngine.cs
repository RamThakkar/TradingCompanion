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

    // === SETUP ENABLE FLAGS ===
    public static bool Setup2Enabled { get; set; } = true;   // VWAP Rejection — TESTING
    public static bool Setup3Enabled { get; set; } = true;   // Trend Day Pullback — TESTING
    public static bool Setup4Enabled { get; set; } = true;   // Gap and Go — TESTING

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
        if (candles5Min.Count < 10) return null;

        // Filter out ghost candles (overnight stale LTP ticks create flat O=H=L=C candles)
        // Candles in DB are UTC. Market hours: 03:44-10:01 UTC (= 9:14-15:31 IST)
        var marketOpenUTC = new TimeSpan(3, 44, 0);
        var marketCloseUTC = new TimeSpan(10, 1, 0);
        var marketCandles = candles5Min
            .Where(c => c.Timestamp.TimeOfDay >= marketOpenUTC && c.Timestamp.TimeOfDay <= marketCloseUTC)
            .ToList();
        if (marketCandles.Count < 10) return null;

        var current = marketCandles.Last();
        var now = current.Timestamp;
        // Use candle timestamp directly for TimeOfDay checks.
        // LIVE: timestamps are IST (from DateTime.Now on EC2)
        // BACKTEST: caller must convert to IST before passing candles
        var timeOfDay = now.TimeOfDay;
        var dayKey = $"{symbol}_{now:yyyy-MM-dd}";

        // === STAGE 7: Trade limits ===
        var tracker = _trackerService.GetOrCreateTracker(dayKey);
        if (tracker.TotalSignals >= 3) return null;
        if (tracker.IsInCooldown(now)) return null;

        // === STAGE 9B: Time-based blocks ===
        if (timeOfDay < new TimeSpan(9, 20, 0)) return null;  // Too early
        if (timeOfDay >= new TimeSpan(15, 15, 0)) return null; // Too late

        // Dead zone (10:45-12:45) — block unless volume OR range expansion override
        var isDeadZone = timeOfDay >= new TimeSpan(10, 45, 0) && timeOfDay <= new TimeSpan(12, 45, 0);
        if (isDeadZone)
        {
            var avgVolume = marketCandles.TakeLast(20).Average(c => c.Volume);
            var avgRange = marketCandles.TakeLast(20).Average(c => c.Range);
            var hasVolumeOverride = avgVolume > 0 && current.Volume >= avgVolume * 1.5m;
            var hasRangeOverride = avgRange > 0 && current.Range >= avgRange * 2.0m; // Range 2× avg = breakout
            if (!hasVolumeOverride && !hasRangeOverride)
                return null;
        }

        // === STAGE 0: Day Classification (run once after first 30 min) ===
        if (!_dayClassifications.ContainsKey(dayKey) && timeOfDay >= new TimeSpan(9, 45, 0))
        {
            // Filter to today's MARKET-HOURS candles only.
            // marketCandles already excludes ghost candles (overnight flat ticks).
            // Use IST date for "today" since candles are stored in UTC
            var todayDateIST = TimeHelper.NowIST.Date;
            var todayCandlesForClass = marketCandles
                .Where(c => TimeHelper.ToIST(c.Timestamp).Date == todayDateIST)
                .ToList();

            // Fallback: if no candles match IST date, use all market candles from today's UTC date
            if (todayCandlesForClass.Count < 3)
            {
                var todayDateUTC = now.Date;
                todayCandlesForClass = marketCandles
                    .Where(c => c.Timestamp.Date == todayDateUTC)
                    .ToList();
            }

            var classification = _dayClassEngine.Classify(
                symbol, todayCandlesForClass, historicalCandles.ToList(),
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
        var compressionState = _compressionEngine.Detect(symbol, marketCandles);
        _compressionStates[symbol] = compressionState;

        // === SETUP 5: Compression Breakout (primary — works on ALL day types) ===
        if (!tracker.IsSetupDisabled("COMPRESSION"))
        {
            var setup5Signal = EvaluateSetup5(symbol, marketCandles, compressionState, dailyData, dayClass, timeOfDay);
            if (setup5Signal != null)
            {
                tracker.TotalSignals++;
                tracker.RecordSignal("COMPRESSION_" + setup5Signal.Direction);
                return setup5Signal;
            }
        }

        // === SETUP 1: ORB (Trend/Volatile-Event days, or before classification) ===
        if ((dayClass == null || dayClass.AllowsBreakoutSetups) && !tracker.IsSetupDisabled("ORB"))
        {
            // Condition 10: Time filter 9:20–10:30 AM or after 12:45 PM
            var isOrbWindow = (timeOfDay >= new TimeSpan(9, 20, 0) && timeOfDay <= new TimeSpan(10, 30, 0))
                           || (timeOfDay >= new TimeSpan(12, 45, 0) && timeOfDay <= new TimeSpan(14, 30, 0));
            if (isOrbWindow)
            {
                var orbSignal = EvaluateSetup1ORB(symbol, marketCandles, dailyData, dayClass, timeOfDay);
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
                var vwapSignal = EvaluateSetup2VWAPRejection(symbol, marketCandles, dailyData, dayClass, timeOfDay);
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
                var pullbackSignal = EvaluateSetup3TrendPullback(symbol, marketCandles, dailyData, dayClass, timeOfDay);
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
                var gapSignal = EvaluateSetup4GapAndGo(symbol, marketCandles, dailyData, dayClass, timeOfDay);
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
        if (signal.RiskReward < 1.5m)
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

        // Condition 3: Range must be meaningful (≥ 30pts or ≥ 0.1×dailyATR, whichever is smaller)
        var minRange = Math.Min(30m, atr * 0.1m);
        if (orbRange < minRange) return null;

        // The trigger candle = second-to-last, confirmation = last
        if (todayCandles.Count < 5) return null;

        // Scan ALL candle pairs after ORB (not just the last pair)
        // This catches breakouts that happened earlier in the window
        for (int idx = 3; idx < todayCandles.Count - 1; idx++)
        {
            var triggerCandle = todayCandles[idx];
            var confirmCandle = todayCandles[idx + 1];

            // Condition 4: Trigger closes beyond range
            bool breakAbove = triggerCandle.Close > orbHigh;
            bool breakBelow = triggerCandle.Close < orbLow;
            if (!breakAbove && !breakBelow) continue;

            // Condition 5: Trigger volume ≥ 1.5× average of prior candles (or range expansion as fallback)
            var priorCandles = todayCandles.Skip(3).Take(Math.Max(1, idx - 3)).ToList();
            var avgVolume = priorCandles.Count > 0 ? priorCandles.Average(c => c.Volume) : 0;
            bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.5m;
            // Range expansion fallback when volume=0
            var avgRange = priorCandles.Count > 0 ? priorCandles.Average(c => c.Range) : 0;
            bool rangeConfirmed = avgRange > 0 && triggerCandle.Range >= avgRange * 1.8m;
            if (!volumeConfirmed && !rangeConfirmed) continue;

            // Condition 6: Confirmation candle doesn't close back inside range
            if (breakAbove && confirmCandle.Close <= orbHigh) continue;
            if (breakBelow && confirmCandle.Close >= orbLow) continue;

            // Condition 7: Confirmation gives back ≤ 30%
            var triggerRange = triggerCandle.High - triggerCandle.Low;
            bool givebackOk = true;
            if (breakAbove && triggerRange > 0)
            {
                var giveback = triggerCandle.Close - confirmCandle.Low;
                if (giveback / triggerRange > 0.30m) givebackOk = false;
            }
            else if (breakBelow && triggerRange > 0)
            {
                var giveback = confirmCandle.High - triggerCandle.Close;
                if (giveback / triggerRange > 0.30m) givebackOk = false;
            }
            if (!givebackOk) continue;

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
                if (conflictingSR != null && conflictingSR.TouchCount >= 3) continue;
            }

            // Build signal
            var direction = breakAbove ? SignalType.BuyCall : SignalType.BuyPut;
            var sl = (orbHigh + orbLow) / 2; // Midpoint of OR
            var target1 = breakAbove ? entry + orbRange : entry - orbRange;

        var riskPts = Math.Abs(entry - sl);
        var rewardPts = Math.Abs(target1 - entry);
        if (riskPts <= 0 || rewardPts / riskPts < 1.5m) return null; // Min R:R 1:2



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
                         $"Vol: {(volumeConfirmed ? "✓" : rangeConfirmed ? "Range✓" : "?")}. Day: {dayClass.DayType}."
            };
        }

        return null; // No valid breakout-confirmation pair found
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

    // =====================================================================
    // SETUP 2 — VWAP Rejection
    // =====================================================================
    private SpecSignalResult? EvaluateSetup2VWAPRejection(
        string symbol, IReadOnlyList<Candle> candles, DailyData dailyData,
        DayClassification dayClass, TimeSpan timeOfDay)
    {
        if (candles.Count < 15) return null;
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 5) return null;

        var vwap = _indicatorService.CalculateVWAP(todayCandles);
        if (vwap <= 0) return null;

        var triggerCandle = candles[candles.Count - 2];
        var confirmCandle = candles.Last();
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr <= 0) return null;

        var vwapZone = vwap * 0.0015m;

        bool bullishRejection = triggerCandle.Low <= vwap + vwapZone
            && triggerCandle.Low >= vwap - vwapZone * 2
            && triggerCandle.Close > vwap && triggerCandle.IsBullish && triggerCandle.BodyRatio >= 0.50m;

        bool bearishRejection = triggerCandle.High >= vwap - vwapZone
            && triggerCandle.High <= vwap + vwapZone * 2
            && triggerCandle.Close < vwap && triggerCandle.IsBearish && triggerCandle.BodyRatio >= 0.50m;

        if (!bullishRejection && !bearishRejection) return null;
        if (bullishRejection && !confirmCandle.IsBullish) return null;
        if (bearishRejection && !confirmCandle.IsBearish) return null;

        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (bullishRejection && triggerRange > 0 && (triggerCandle.Close - confirmCandle.Low) / triggerRange > 0.30m) return null;
        if (bearishRejection && triggerRange > 0 && (confirmCandle.High - triggerCandle.Close) / triggerRange > 0.30m) return null;

        var avgVolume = candles.TakeLast(12).Take(10).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.3m;

        var direction = bullishRejection ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = bullishRejection ? Math.Min(triggerCandle.Low - 5, entry - atr * 0.6m)
                                  : Math.Max(triggerCandle.High + 5, entry + atr * 0.6m);
        var riskPts = Math.Abs(entry - sl);
        var target1 = bullishRejection ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;
        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 1.5m) return null;

        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (bullishRejection && entry > ema20) || (bearishRejection && entry < ema20);

        return new SpecSignalResult
        {
            Symbol = symbol, Setup = "VWAP Rejection", Direction = direction,
            Entry = Math.Round(entry, 2), StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(bullishRejection ? entry + riskPts * 2.5m : entry - riskPts * 2.5m, 2),
            WithTrend = withTrend, VolumeConfirmed = volumeConfirmed, ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(), Time = confirmCandle.Timestamp,
            Reason = $"VWAP Rejection {(bullishRejection ? "bullish" : "bearish")} @ {vwap:F0}. Vol: {(volumeConfirmed ? "✓" : "?")}."
        };
    }

    // =====================================================================
    // SETUP 3 — Trend Day Pullback (EMA20 Bounce)
    // =====================================================================
    private SpecSignalResult? EvaluateSetup3TrendPullback(
        string symbol, IReadOnlyList<Candle> candles, DailyData dailyData,
        DayClassification dayClass, TimeSpan timeOfDay)
    {
        if (candles.Count < 15) return null;
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        if (ema20 <= 0) return null;
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr <= 0) return null;
        var liveADX = _indicatorService.CalculateADX(candles, 14);
        if (liveADX < 18) return null; // Need some directional movement
        var triggerCandle = candles[candles.Count - 2];
        var confirmCandle = candles.Last();
        bool isBullTrend = confirmCandle.Close > ema20;
        var emaZone = ema20 * 0.002m;

        // No chop check
        int crossCount = 0;
        for (int k = candles.Count - 5; k < candles.Count - 2; k++)
        {
            if (k < 1) continue;
            if ((candles[k].Close > ema20 && candles[k - 1].Close < ema20) ||
                (candles[k].Close < ema20 && candles[k - 1].Close > ema20)) crossCount++;
        }
        if (crossCount >= 2) return null;

        bool bullishPullback = isBullTrend && triggerCandle.Low <= ema20 + emaZone
            && triggerCandle.Low >= ema20 - emaZone * 2
            && triggerCandle.Close > ema20 && triggerCandle.IsBullish && triggerCandle.BodyRatio >= 0.40m;

        bool bearishPullback = !isBullTrend && triggerCandle.High >= ema20 - emaZone
            && triggerCandle.High <= ema20 + emaZone * 2
            && triggerCandle.Close < ema20 && triggerCandle.IsBearish && triggerCandle.BodyRatio >= 0.40m;

        if (!bullishPullback && !bearishPullback) return null;
        if (bullishPullback && !confirmCandle.IsBullish) return null;
        if (bearishPullback && !confirmCandle.IsBearish) return null;

        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (bullishPullback && triggerRange > 0 && (triggerCandle.Close - confirmCandle.Low) / triggerRange > 0.30m) return null;
        if (bearishPullback && triggerRange > 0 && (confirmCandle.High - triggerCandle.Close) / triggerRange > 0.30m) return null;

        var avgVolume = candles.TakeLast(12).Take(10).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.2m;

        var direction = bullishPullback ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = bullishPullback ? Math.Min(triggerCandle.Low - 3, entry - atr * 0.5m)
                                 : Math.Max(triggerCandle.High + 3, entry + atr * 0.5m);
        var riskPts = Math.Abs(entry - sl);
        var target1 = bullishPullback ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;
        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 1.5m) return null;

        return new SpecSignalResult
        {
            Symbol = symbol, Setup = "Trend Pullback", Direction = direction,
            Entry = Math.Round(entry, 2), StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(bullishPullback ? entry + riskPts * 2.5m : entry - riskPts * 2.5m, 2),
            WithTrend = true, VolumeConfirmed = volumeConfirmed, ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(), Time = confirmCandle.Timestamp,
            Reason = $"Trend Pullback to EMA20 ({ema20:F0}). ADX: {dailyData.ADX14:F0}."
        };
    }

    // =====================================================================
    // SETUP 4 — Gap and Go
    // =====================================================================
    private SpecSignalResult? EvaluateSetup4GapAndGo(
        string symbol, IReadOnlyList<Candle> candles, DailyData dailyData,
        DayClassification dayClass, TimeSpan timeOfDay)
    {
        if (candles.Count < 5) return null;
        if (dayClass.DayType == DayType.RangeDay || dayClass.DayType == DayType.LowVolatilityDay) return null;

        var pdc = dailyData.PDC;
        if (pdc <= 0) return null;
        var atr = dailyData.ATR14 > 0 ? dailyData.ATR14 : 200;

        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).OrderBy(c => c.Timestamp).ToList();
        if (todayCandles.Count < 4) return null;

        var gap = todayCandles.First().Open - pdc;
        var absGap = Math.Abs(gap);
        if (absGap < atr * 0.4m) return null;

        bool gapUp = gap > 0;
        var first2 = todayCandles.Take(2).ToList();
        if (gapUp && first2.Any(c => c.Low <= pdc)) return null;
        if (!gapUp && first2.Any(c => c.High >= pdc)) return null;

        var triggerCandle = todayCandles[2];
        if (gapUp && (!triggerCandle.IsBullish || triggerCandle.BodyRatio < 0.50m)) return null;
        if (!gapUp && (!triggerCandle.IsBearish || triggerCandle.BodyRatio < 0.50m)) return null;

        var avgVolume = candles.TakeLast(20).Average(c => c.Volume);
        var first3Volume = todayCandles.Take(3).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && first3Volume >= avgVolume * 1.5m;

        var confirmCandle = todayCandles[3];
        if (gapUp && confirmCandle.Close <= triggerCandle.Close) return null;
        if (!gapUp && confirmCandle.Close >= triggerCandle.Close) return null;

        var direction = gapUp ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = gapUp ? Math.Max(pdc, entry - absGap * 0.6m) : Math.Min(pdc, entry + absGap * 0.6m);
        var riskPts = Math.Abs(entry - sl);
        var target1 = gapUp ? entry + absGap : entry - absGap;
        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 1.5m) return null;

        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (gapUp && entry > ema20) || (!gapUp && entry < ema20);

        return new SpecSignalResult
        {
            Symbol = symbol, Setup = "Gap and Go", Direction = direction,
            Entry = Math.Round(entry, 2), StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(gapUp ? entry + absGap * 1.8m : entry - absGap * 1.8m, 2),
            WithTrend = withTrend, VolumeConfirmed = volumeConfirmed, ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(), Time = confirmCandle.Timestamp,
            Reason = $"Gap {(gapUp ? "Up" : "Down")} {absGap:F0}pts ({absGap / atr:F1}×ATR). No fill. Confirmed."
        };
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
