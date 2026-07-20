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
    private readonly BreakoutRetestEngine _retestEngine;
    private readonly ILogger<SpecSignalEngine> _logger;

    // Per-symbol compression state (persists across candle closes via singleton)
    private Dictionary<string, CompressionState> _compressionStates => _trackerService.CompressionStates;

    // Per-symbol day classification (set once per day via singleton)
    private Dictionary<string, DayClassification> _dayClassifications => _trackerService.DayClassifications;

    // === SETUP ENABLE FLAGS ===
    public static bool Setup1Enabled { get; set; } = false;  // ORB — DISABLED (25% WR, -92pts in backtest)
    public static bool Setup2Enabled { get; set; } = false;  // VWAP Rejection — DISABLED (39% WR, -117pts in backtest)
    public static bool Setup3Enabled { get; set; } = true;   // Trend Day Pullback — ENABLED (43% WR, +113pts)
    public static bool Setup4Enabled { get; set; } = true;   // Gap and Go — ENABLED (100% WR, +39pts)

    public SpecSignalEngine(
        CompressionDetectionEngine compressionEngine,
        DayClassificationEngine dayClassEngine,
        ITechnicalIndicatorService indicatorService,
        SignalTrackerService trackerService,
        SupportResistanceEngine srEngine,
        BreakoutRetestEngine retestEngine,
        ILogger<SpecSignalEngine> logger)
    {
        _compressionEngine = compressionEngine;
        _dayClassEngine = dayClassEngine;
        _indicatorService = indicatorService;
        _trackerService = trackerService;
        _srEngine = srEngine;
        _retestEngine = retestEngine;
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
        // Candles may be in IST or UTC depending on source:
        //   - Backfilled (DB via Angel One API): UTC timestamps (03:44-10:01 = market hours)
        //   - Live (EC2 DateTime.Now): IST timestamps (09:14-15:31 = market hours)
        //   - Backtest (DiagnosticController): converted to IST (09:14-15:31)
        // Accept BOTH ranges to handle all cases:
        var marketOpenUTC = new TimeSpan(3, 44, 0);
        var marketCloseUTC = new TimeSpan(10, 1, 0);
        var marketOpenIST = new TimeSpan(9, 14, 0);
        var marketCloseIST = new TimeSpan(15, 31, 0);
        var marketCandles = candles5Min
            .Where(c =>
            {
                var t = c.Timestamp.TimeOfDay;
                return (t >= marketOpenUTC && t <= marketCloseUTC)   // UTC range
                    || (t >= marketOpenIST && t <= marketCloseIST);  // IST range
            })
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
        if (tracker.TotalSignals >= 3)
        {
            _logger.LogDebug("[ENGINE] {Symbol} blocked: max signals reached ({Count}/3)", symbol, tracker.TotalSignals);
            return null;
        }
        if (tracker.IsInCooldown(now))
        {
            _logger.LogDebug("[ENGINE] {Symbol} blocked: in cooldown period", symbol);
            return null;
        }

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

        // === STAGE 5A: Compression Detection ===
        // KEY FIX: Keep armed state for up to 30 minutes to let breakout fire.
        // After 30 min without breakout, re-evaluate — if conditions no longer hold
        // (range expanded, volume diluted), downgrade from armed.
        var existingCompression = _compressionStates.GetValueOrDefault(symbol);
        CompressionState compressionState;
        
        if (existingCompression != null && existingCompression.IsArmed
            && existingCompression.DetectedAt.Date == now.Date
            && (now - existingCompression.DetectedAt).TotalMinutes <= 30)
        {
            // Armed for ≤ 30 min — keep existing state (breakout candle may expand range)
            compressionState = existingCompression;
        }
        else
        {
            // Not armed, OR armed > 30 min (re-evaluate — conditions may have changed)
            compressionState = _compressionEngine.Detect(symbol, marketCandles);
            _compressionStates[symbol] = compressionState;
        }

        // === SETUP 5: Compression Breakout (primary — works on ALL day types) ===
        if (!tracker.IsSetupDisabled("COMPRESSION"))
        {
            var setup5Signal = EvaluateSetup5(symbol, marketCandles, compressionState, dailyData, dayClass, timeOfDay);
            if (setup5Signal != null)
            {
                var signalKey = "COMPRESSION_" + setup5Signal.Direction;
                if (!tracker.HasFired(signalKey))
                {
                    tracker.TotalSignals++;
                    tracker.RecordSignal(signalKey);
                    // Clear armed state so it doesn't fire again on same compression
                    _compressionStates[symbol] = new CompressionState { Symbol = symbol };
                    // Register for Setup 6 (Breakout Retest)
                    _retestEngine.RegisterBreakout(symbol, now, new BreakoutLevel
                    {
                        Symbol = symbol,
                        Direction = setup5Signal.Direction,
                        BrokenPrice = setup5Signal.Direction == SignalType.BuyCall ? compressionState.RangeHigh : compressionState.RangeLow,
                        OriginalRangeWidth = compressionState.RangeWidth,
                        OriginalTarget1 = setup5Signal.Target1,
                        OriginalTarget2 = setup5Signal.Target2,
                        OriginalSetup = "Compression",
                        DayType = setup5Signal.DayType,
                        SignalTime = now,
                        ExpiresAt = now.AddMinutes(90)
                    });
                    return setup5Signal;
                }
            }
        }

        // === SETUP 1: ORB (Trend/Volatile-Event days, or before classification) ===
        if (Setup1Enabled && (dayClass == null || dayClass.AllowsBreakoutSetups) && !tracker.IsSetupDisabled("ORB"))
        {
            // Condition 10: Time filter 9:20–10:30 AM or after 12:45 PM
            var isOrbWindow = (timeOfDay >= new TimeSpan(9, 20, 0) && timeOfDay <= new TimeSpan(10, 30, 0))
                           || (timeOfDay >= new TimeSpan(12, 45, 0) && timeOfDay <= new TimeSpan(14, 30, 0));
            if (isOrbWindow)
            {
                var orbSignal = EvaluateSetup1ORB(symbol, marketCandles, dailyData, dayClass, timeOfDay);
                if (orbSignal != null)
                {
                    var signalKey = "ORB_" + orbSignal.Direction;
                    if (!tracker.HasFired(signalKey))
                    {
                        tracker.TotalSignals++;
                        tracker.RecordSignal(signalKey);
                        return orbSignal;
                    }
                }
            }
        }

        // === SETUP 2: VWAP Rejection ===
        if (Setup2Enabled && dayClass != null && !tracker.IsSetupDisabled("VWAP"))
        {
            if (timeOfDay >= new TimeSpan(10, 0, 0) && timeOfDay <= new TimeSpan(14, 30, 0))
            {
                var vwapSignal = EvaluateSetup2VWAPRejection(symbol, marketCandles, dailyData, dayClass, timeOfDay);
                if (vwapSignal != null)
                {
                    var signalKey = "VWAP_" + vwapSignal.Direction;
                    if (!tracker.HasFired(signalKey))
                    {
                        tracker.TotalSignals++;
                        tracker.RecordSignal(signalKey);
                        return vwapSignal;
                    }
                }
            }
        }

        // === SETUP 3: Trend Day Pullback ===
        if (Setup3Enabled && dayClass != null && dayClass.AllowsBreakoutSetups && !tracker.IsSetupDisabled("PULLBACK"))
        {
            if (timeOfDay >= new TimeSpan(10, 30, 0) && timeOfDay <= new TimeSpan(14, 30, 0))
            {
                var pullbackSignal = EvaluateSetup3TrendPullback(symbol, marketCandles, dailyData, dayClass, timeOfDay);
                if (pullbackSignal != null)
                {
                    var signalKey = "PULLBACK_" + pullbackSignal.Direction;
                    if (!tracker.HasFired(signalKey))
                    {
                        tracker.TotalSignals++;
                        tracker.RecordSignal(signalKey);
                        return pullbackSignal;
                    }
                }
            }
        }

        // === SETUP 4: Gap and Go ===
        if (Setup4Enabled && dayClass != null && !tracker.IsSetupDisabled("GAPGO"))
        {
            if (timeOfDay >= new TimeSpan(9, 20, 0) && timeOfDay <= new TimeSpan(9, 50, 0))
            {
                var gapSignal = EvaluateSetup4GapAndGo(symbol, marketCandles, dailyData, dayClass, timeOfDay);
                if (gapSignal != null)
                {
                    var signalKey = "GAPGO_" + gapSignal.Direction;
                    if (!tracker.HasFired(signalKey))
                    {
                        tracker.TotalSignals++;
                        tracker.RecordSignal(signalKey);
                        return gapSignal;
                    }
                }
            }
        }

        // === SETUP 6: Breakout Retest ("Second Chance Entry") ===
        // Runs after Setup 1/5 fires — watches for pullback to broken level
        if (!tracker.IsSetupDisabled("RETEST"))
        {
            var retestSignal = _retestEngine.Evaluate(symbol, marketCandles, now);
            if (retestSignal != null)
            {
                var signalKey = "RETEST_" + retestSignal.Direction;
                if (!tracker.HasFired(signalKey))
                {
                    tracker.TotalSignals++;
                    tracker.RecordSignal(signalKey);
                    return retestSignal;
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
        if (!compression.IsArmed)
        {
            // Only log occasionally (not every candle) — compression Detect() already logs details
            return null;
        }

        // Need at least 2 candles after compression detection for trigger + confirmation
        if (candles.Count < 2)
        {
            _logger.LogDebug("[SETUP5] {Symbol} rejected: insufficient candles ({Count} < 2) after compression armed", symbol, candles.Count);
            return null;
        }

        var triggerCandle = candles[candles.Count - 2]; // Previous candle = potential trigger
        var confirmCandle = candles.Last();             // Current candle = confirmation

        var currentAtr = _indicatorService.CalculateATR(candles, 14);
        if (currentAtr <= 0)
        {
            _logger.LogDebug("[SETUP5] {Symbol} rejected: ATR <= 0", symbol);
            return null;
        }

        // Check breakout with confirmation (logging inside CheckBreakout)
        var signal = _compressionEngine.CheckBreakout(compression, triggerCandle, confirmCandle, currentAtr);
        if (signal == null) return null;

        // === STAGE 9F: Minimum R:R 1.5 ===
        if (signal.RiskReward < 1.5m)
        {
            _logger.LogDebug("[SETUP5] {Symbol} rejected: R:R {RR:F1} < 1.5", symbol, signal.RiskReward);
            return null;
        }

        // === Build signal result ===
        var direction = signal.Direction == "BuyCall" ? SignalType.BuyCall : SignalType.BuyPut;
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (direction == SignalType.BuyCall && confirmCandle.Close > ema20)
                     || (direction == SignalType.BuyPut && confirmCandle.Close < ema20);

        _logger.LogInformation("[SETUP5] {Symbol} SIGNAL FIRED: {Dir} @ {Entry:F0}, Range={Low:F0}-{High:F0} ({Width:F0}pts), R:R={RR:F1}",
            symbol, direction, signal.Entry, compression.RangeLow, compression.RangeHigh, compression.RangeWidth, signal.RiskReward);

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
        DayClassification? dayClass,
        TimeSpan timeOfDay)
    {
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 4)
        {
            _logger.LogDebug("[SETUP1] {Symbol} rejected: not enough today candles ({Count} < 4)", symbol, todayCandles.Count);
            return null;
        }

        // ORB = first 3 candles (first 15 min on 5-min)
        var orbCandles = todayCandles.Take(3).ToList();
        var orbHigh = orbCandles.Max(c => c.High);
        var orbLow = orbCandles.Min(c => c.Low);
        var orbRange = orbHigh - orbLow;

        var atr = dailyData.ATR14 > 0 ? dailyData.ATR14 : 200;

        // Condition 3: Range must be meaningful: Min(30, 0.1×dailyATR) (~24pts for NIFTY)
        var minRange = Math.Min(30m, atr * 0.1m);
        if (orbRange < minRange)
        {
            _logger.LogDebug("[SETUP1] {Symbol} rejected: ORB range {Range:F0}pts < min {Min:F0}pts", symbol, orbRange, minRange);
            return null;
        }

        // Need at least ORB (3) + trigger + confirm = 5 candles
        if (todayCandles.Count < 5)
        {
            _logger.LogDebug("[SETUP1] {Symbol} rejected: need 5+ candles, have {Count}", symbol, todayCandles.Count);
            return null;
        }

        // Scan ALL candle pairs after ORB (index 3 onwards)
        // Once one valid trigger fires for the day, stop scanning
        string lastRejectReason = "";
        for (int idx = 3; idx < todayCandles.Count - 1; idx++)
        {
            var triggerCandle = todayCandles[idx];
            var confirmCandle = todayCandles[idx + 1];

            // Condition 4: Trigger closes beyond range
            bool breakAbove = triggerCandle.Close > orbHigh;
            bool breakBelow = triggerCandle.Close < orbLow;
            if (!breakAbove && !breakBelow)
            {
                lastRejectReason = $"candle[{idx}] no breakout (Close={triggerCandle.Close:F0}, ORB={orbLow:F0}-{orbHigh:F0})";
                continue;
            }

            // Condition 5: Volume ≥ 1.5× avg OR range expansion ≥ 1.5× avg (fallback when volume=0)
            // For the first post-ORB candle (idx=3), use ORB candles as reference
            // Exclude the opening candle (idx 0) from range baseline — it's always an outlier
            var priorCandles = idx > 3
                ? todayCandles.Skip(3).Take(idx - 3).ToList()
                : orbCandles;
            var avgVolume = priorCandles.Average(c => c.Volume);
            bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.5m;
            // Range expansion fallback when volume=0 or insufficient
            // Use median-like approach: exclude the max-range candle from average to avoid opening bar skew
            var priorRanges = priorCandles.Select(c => c.Range).OrderBy(r => r).ToList();
            var rangeBaseline = priorRanges.Count > 2
                ? priorRanges.Take(priorRanges.Count - 1).Average() // Exclude highest range
                : priorRanges.Average();
            bool rangeConfirmed = rangeBaseline > 0 && triggerCandle.Range >= rangeBaseline * 1.5m;
            if (!volumeConfirmed && !rangeConfirmed)
            {
                lastRejectReason = $"candle[{idx}] no volume/range confirm (vol={triggerCandle.Volume}, avgVol={avgVolume:F0}, range={triggerCandle.Range:F0}, baseline={rangeBaseline:F0})";
                continue;
            }

            // Condition 6: Confirmation candle doesn't close back inside range
            if (breakAbove && confirmCandle.Close <= orbHigh)
            {
                lastRejectReason = $"candle[{idx}] confirm closed back inside (confirm.Close={confirmCandle.Close:F0} <= orbHigh={orbHigh:F0})";
                continue;
            }
            if (breakBelow && confirmCandle.Close >= orbLow)
            {
                lastRejectReason = $"candle[{idx}] confirm closed back inside (confirm.Close={confirmCandle.Close:F0} >= orbLow={orbLow:F0})";
                continue;
            }

            // Condition 7: Confirmation gives back ≤ 30%
            var triggerRange = triggerCandle.High - triggerCandle.Low;
            bool givebackOk = true;
            decimal givebackPct = 0;
            if (breakAbove && triggerRange > 0)
            {
                var giveback = triggerCandle.Close - confirmCandle.Low;
                givebackPct = giveback / triggerRange;
                if (givebackPct > 0.30m) givebackOk = false;
            }
            else if (breakBelow && triggerRange > 0)
            {
                var giveback = confirmCandle.High - triggerCandle.Close;
                givebackPct = giveback / triggerRange;
                if (givebackPct > 0.30m) givebackOk = false;
            }
            if (!givebackOk)
            {
                lastRejectReason = $"candle[{idx}] giveback {givebackPct:P0} > 30% threshold";
                continue;
            }

            // Condition 8: Direction agrees with trend bias
            var ema20 = _indicatorService.CalculateEMA(candles, 20);
            bool withTrend = (breakAbove && confirmCandle.Close > ema20)
                          || (breakBelow && confirmCandle.Close < ema20);

            // Condition 9: No conflicting S/R within 0.5×ATR of entry
            var entry = confirmCandle.Close;
            var srLevels = _srEngine.CalculateLevels(candles);
            bool srBlocked = false;
            if (srLevels.Count > 0)
            {
                var srConflictZone = atr * 0.5m;
                var conflictingSR = srLevels.FirstOrDefault(sr =>
                    Math.Abs(sr.Price - entry) <= srConflictZone
                    && ((breakAbove && sr.Type == SRType.Resistance) || (breakBelow && sr.Type == SRType.Support)));
                if (conflictingSR != null && conflictingSR.TouchCount >= 3)
                {
                    lastRejectReason = $"candle[{idx}] S/R conflict @ {conflictingSR.Price:F0} (touches={conflictingSR.TouchCount})";
                    srBlocked = true;
                }
            }
            if (srBlocked) continue;

            // Build signal
            var direction = breakAbove ? SignalType.BuyCall : SignalType.BuyPut;
            var sl = (orbHigh + orbLow) / 2; // Midpoint of OR
            var target1 = breakAbove ? entry + orbRange : entry - orbRange;

            var riskPts = Math.Abs(entry - sl);
            var rewardPts = Math.Abs(target1 - entry);
            if (riskPts <= 0 || rewardPts / riskPts < 1.5m)
            {
                lastRejectReason = $"candle[{idx}] R:R {(riskPts > 0 ? rewardPts / riskPts : 0):F1} < 1.5 (risk={riskPts:F0}, reward={rewardPts:F0})";
                continue; // Try next candle pair instead of returning null
            }

            _logger.LogInformation("[SETUP1] {Symbol} SIGNAL FIRED: {Dir} @ {Entry:F0}, ORB={Low:F0}-{High:F0} ({Range:F0}pts), Vol={VolOk}, Range={RangeOk}",
                symbol, direction, entry, orbLow, orbHigh, orbRange, volumeConfirmed, rangeConfirmed);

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
                DayType = dayClass?.DayType.ToString() ?? "Unknown",
                Time = confirmCandle.Timestamp,
                Reason = $"ORB Break {(breakAbove ? "above" : "below")} {(breakAbove ? orbHigh : orbLow):F0}. " +
                         $"Range: {orbRange:F0}pts ({orbRange / atr:F1}×ATR). " +
                         $"Vol: {(volumeConfirmed ? "✓" : rangeConfirmed ? "Range✓" : "?")}. Day: {dayClass?.DayType}."
            };
        }

        if (!string.IsNullOrEmpty(lastRejectReason))
        {
            _logger.LogDebug("[SETUP1] {Symbol} rejected (last reason): {Reason}", symbol, lastRejectReason);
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
        if (candles.Count < 15)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: insufficient candles ({Count} < 15)", symbol, candles.Count);
            return null;
        }
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 5)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: not enough today candles ({Count} < 5)", symbol, todayCandles.Count);
            return null;
        }

        var vwap = _indicatorService.CalculateVWAP(todayCandles);
        if (vwap <= 0)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: VWAP={VWAP} <= 0", symbol, vwap);
            return null;
        }

        var triggerCandle = candles[candles.Count - 2];
        var confirmCandle = candles.Last();
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr <= 0)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: ATR <= 0", symbol);
            return null;
        }

        var vwapZone = vwap * 0.0015m;

        // === VWAP Touch Detection ===
        // Path A: Trigger candle alone has wick touch + body >= 40% + direction
        // Path B: Trigger wick touches VWAP + confirm candle provides the body/direction
        //         (split across trigger/confirm candles)

        bool triggerWickTouchBull = triggerCandle.Low <= vwap + vwapZone
            && triggerCandle.Low >= vwap - vwapZone * 2;
        bool triggerWickTouchBear = triggerCandle.High >= vwap - vwapZone
            && triggerCandle.High <= vwap + vwapZone * 2;

        // Path A: Full rejection on trigger candle (lowered from 50% to 40% body)
        bool bullishRejectionA = triggerWickTouchBull
            && triggerCandle.Close > vwap && triggerCandle.IsBullish && triggerCandle.BodyRatio >= 0.40m;

        bool bearishRejectionA = triggerWickTouchBear
            && triggerCandle.Close < vwap && triggerCandle.IsBearish && triggerCandle.BodyRatio >= 0.40m;

        // Path B: Split pattern — trigger touches VWAP, confirm provides body/direction
        // Trigger just needs the wick touch (even if body is small/doji)
        // Confirm needs to be strong in the rejection direction with body >= 40%
        bool bullishRejectionB = !bullishRejectionA  // Only if Path A didn't match
            && triggerWickTouchBull
            && triggerCandle.Low <= vwap + vwapZone  // Wick definitely reached VWAP
            && confirmCandle.Close > vwap && confirmCandle.IsBullish && confirmCandle.BodyRatio >= 0.40m;

        bool bearishRejectionB = !bearishRejectionA
            && triggerWickTouchBear
            && triggerCandle.High >= vwap - vwapZone
            && confirmCandle.Close < vwap && confirmCandle.IsBearish && confirmCandle.BodyRatio >= 0.40m;

        bool bullishRejection = bullishRejectionA || bullishRejectionB;
        bool bearishRejection = bearishRejectionA || bearishRejectionB;

        if (!bullishRejection && !bearishRejection)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: no VWAP rejection pattern. VWAP={VWAP:F0}, TriggerLow={Low:F0}, TriggerHigh={High:F0}, TriggerClose={Close:F0}, BodyRatio={BR:F2}",
                symbol, vwap, triggerCandle.Low, triggerCandle.High, triggerCandle.Close, triggerCandle.BodyRatio);
            return null;
        }

        // Confirmation direction check (only for Path A; Path B already checked confirm direction)
        if (bullishRejectionA && !confirmCandle.IsBullish)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: bullish rejection but confirm candle bearish", symbol);
            return null;
        }
        if (bearishRejectionA && !confirmCandle.IsBearish)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: bearish rejection but confirm candle bullish", symbol);
            return null;
        }

        // Giveback check
        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (bullishRejection && triggerRange > 0)
        {
            var givebackPct = (triggerCandle.Close - confirmCandle.Low) / triggerRange;
            if (givebackPct > 0.30m)
            {
                _logger.LogDebug("[SETUP2] {Symbol} rejected: giveback {GB:P0} > 30% threshold", symbol, givebackPct);
                return null;
            }
        }
        if (bearishRejection && triggerRange > 0)
        {
            var givebackPct = (confirmCandle.High - triggerCandle.Close) / triggerRange;
            if (givebackPct > 0.30m)
            {
                _logger.LogDebug("[SETUP2] {Symbol} rejected: giveback {GB:P0} > 30% threshold", symbol, givebackPct);
                return null;
            }
        }

        var avgVolume = candles.TakeLast(12).Take(10).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.3m;

        var direction = bullishRejection ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = bullishRejection ? Math.Min(triggerCandle.Low - 5, entry - atr * 0.6m)
                                  : Math.Max(triggerCandle.High + 5, entry + atr * 0.6m);
        var riskPts = Math.Abs(entry - sl);
        var target1 = bullishRejection ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;
        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 1.5m)
        {
            _logger.LogDebug("[SETUP2] {Symbol} rejected: R:R {RR:F1} < 1.5 (risk={Risk:F0})", symbol,
                riskPts > 0 ? Math.Abs(target1 - entry) / riskPts : 0, riskPts);
            return null;
        }

        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var withTrend = (bullishRejection && entry > ema20) || (bearishRejection && entry < ema20);
        var pathUsed = (bullishRejectionA || bearishRejectionA) ? "A(trigger)" : "B(split)";

        _logger.LogInformation("[SETUP2] {Symbol} SIGNAL FIRED: {Dir} @ {Entry:F0}, VWAP={VWAP:F0}, Path={Path}",
            symbol, direction, entry, vwap, pathUsed);

        return new SpecSignalResult
        {
            Symbol = symbol, Setup = "VWAP Rejection", Direction = direction,
            Entry = Math.Round(entry, 2), StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(bullishRejection ? entry + riskPts * 2.5m : entry - riskPts * 2.5m, 2),
            WithTrend = withTrend, VolumeConfirmed = volumeConfirmed, ConfirmationPassed = true,
            DayType = dayClass.DayType.ToString(), Time = confirmCandle.Timestamp,
            Reason = $"VWAP Rejection {(bullishRejection ? "bullish" : "bearish")} @ {vwap:F0}. Path: {pathUsed}. Vol: {(volumeConfirmed ? "✓" : "?")}."
        };
    }

    // =====================================================================
    // SETUP 3 — Trend Day Pullback (EMA20 Bounce)
    // =====================================================================
    private SpecSignalResult? EvaluateSetup3TrendPullback(
        string symbol, IReadOnlyList<Candle> candles, DailyData dailyData,
        DayClassification dayClass, TimeSpan timeOfDay)
    {
        if (candles.Count < 15)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: insufficient candles ({Count} < 15)", symbol, candles.Count);
            return null;
        }
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        if (ema20 <= 0)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: EMA20={EMA} <= 0", symbol, ema20);
            return null;
        }
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr <= 0)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: ATR={ATR} <= 0", symbol, atr);
            return null;
        }
        // Use live ADX from 5-min candles (not frozen dailyData.ADX14)
        var liveADX = _indicatorService.CalculateADX(candles, 14);
        
        // Sanity check: flag if ADX seems frozen/unrealistic
        if (liveADX <= 0)
        {
            _logger.LogWarning("[SETUP3] {Symbol} ADX sanity check: liveADX={ADX} (possibly broken calculation). Candles: {Count}", symbol, liveADX, candles.Count);
        }
        
        if (liveADX < 18)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: liveADX {ADX:F1} < 18 threshold", symbol, liveADX);
            return null;
        }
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
        if (crossCount >= 2)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: choppy market, EMA crossCount={Count} >= 2", symbol, crossCount);
            return null;
        }

        bool bullishPullback = isBullTrend && triggerCandle.Low <= ema20 + emaZone
            && triggerCandle.Low >= ema20 - emaZone * 2
            && triggerCandle.Close > ema20 && triggerCandle.IsBullish && triggerCandle.BodyRatio >= 0.40m;

        bool bearishPullback = !isBullTrend && triggerCandle.High >= ema20 - emaZone
            && triggerCandle.High <= ema20 + emaZone * 2
            && triggerCandle.Close < ema20 && triggerCandle.IsBearish && triggerCandle.BodyRatio >= 0.40m;

        if (!bullishPullback && !bearishPullback)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: no pullback to EMA20 ({EMA:F0}). Trend={Trend}, TriggerLow={Low:F0}, TriggerHigh={High:F0}, BodyRatio={BR:F2}",
                symbol, ema20, isBullTrend ? "Bull" : "Bear", triggerCandle.Low, triggerCandle.High, triggerCandle.BodyRatio);
            return null;
        }
        if (bullishPullback && !confirmCandle.IsBullish)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: bullish pullback but confirm candle bearish", symbol);
            return null;
        }
        if (bearishPullback && !confirmCandle.IsBearish)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: bearish pullback but confirm candle bullish", symbol);
            return null;
        }

        var triggerRange = triggerCandle.High - triggerCandle.Low;
        if (bullishPullback && triggerRange > 0)
        {
            var givebackPct = (triggerCandle.Close - confirmCandle.Low) / triggerRange;
            if (givebackPct > 0.30m)
            {
                _logger.LogDebug("[SETUP3] {Symbol} rejected: giveback {GB:P0} > 30% threshold", symbol, givebackPct);
                return null;
            }
        }
        if (bearishPullback && triggerRange > 0)
        {
            var givebackPct = (confirmCandle.High - triggerCandle.Close) / triggerRange;
            if (givebackPct > 0.30m)
            {
                _logger.LogDebug("[SETUP3] {Symbol} rejected: giveback {GB:P0} > 30% threshold", symbol, givebackPct);
                return null;
            }
        }

        var avgVolume = candles.TakeLast(12).Take(10).Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && triggerCandle.Volume >= avgVolume * 1.2m;

        var direction = bullishPullback ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        var sl = bullishPullback ? Math.Min(triggerCandle.Low - 3, entry - atr * 0.5m)
                                 : Math.Max(triggerCandle.High + 3, entry + atr * 0.5m);
        var riskPts = Math.Abs(entry - sl);
        var target1 = bullishPullback ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;
        if (riskPts <= 0 || Math.Abs(target1 - entry) / riskPts < 1.5m)
        {
            _logger.LogDebug("[SETUP3] {Symbol} rejected: R:R {RR:F1} < 1.5 (risk={Risk:F0}, reward={Reward:F0})",
                symbol, riskPts > 0 ? Math.Abs(target1 - entry) / riskPts : 0, riskPts, Math.Abs(target1 - entry));
            return null;
        }

        _logger.LogInformation("[SETUP3] {Symbol} SIGNAL FIRED: {Dir} @ {Entry:F0}, SL={SL:F0}, T1={T1:F0}, ADX={ADX:F1}",
            symbol, direction, entry, sl, target1, liveADX);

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
