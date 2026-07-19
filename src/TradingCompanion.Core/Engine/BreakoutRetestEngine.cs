using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Setup 6 — Breakout Retest ("Second Chance Entry")
/// 
/// Fires AFTER a confirmed breakout (Setup 1 ORB or Setup 5 Compression) when
/// price pulls back to retest the broken level and gets rejected.
///
/// Higher win rate than the original breakout because:
/// 1. You already have evidence the breakout is real
/// 2. The retest gives a much tighter SL (just beyond the retest wick)
/// 3. Old resistance becoming new support is a high-probability pattern
///
/// Gates:
/// - Only after Setup 1/5 has fired AND confirmed today
/// - Trend Day or Volatile-Event Day
/// - Within 90 minutes of original breakout
///
/// Detection:
/// 1. Price returns to broken level (retest zone)
/// 2. Retest candle wicks into zone but DOESN'T close beyond (rejection)
/// 3. Confirmation candle resumes breakout direction
/// 4. Volume increases on confirmation vs retest
/// </summary>
public class BreakoutRetestEngine
{
    private readonly ILogger<BreakoutRetestEngine> _logger;

    // Track active breakout levels awaiting retest (per symbol, per day)
    private readonly Dictionary<string, List<BreakoutLevel>> _activeBreakouts = new();

    public BreakoutRetestEngine(ILogger<BreakoutRetestEngine> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Register a confirmed breakout from Setup 1 (ORB) or Setup 5 (Compression).
    /// Called by SpecSignalEngine when those setups fire.
    /// </summary>
    public void RegisterBreakout(string symbol, DateTime signalTime, BreakoutLevel level)
    {
        var dayKey = $"{symbol}_{signalTime:yyyy-MM-dd}";

        if (!_activeBreakouts.ContainsKey(dayKey))
            _activeBreakouts[dayKey] = new List<BreakoutLevel>();

        // Only keep breakouts from today
        _activeBreakouts[dayKey].Add(level);

        _logger.LogInformation(
            "[SETUP6] Registered breakout for retest watch: {Symbol} {Dir} @ {Level:F0}, window until {Expiry:HH:mm}",
            symbol, level.Direction, level.BrokenPrice, level.ExpiresAt);

        // Clean old days
        var oldKeys = _activeBreakouts.Keys
            .Where(k => !k.EndsWith(signalTime.ToString("yyyy-MM-dd")))
            .ToList();
        foreach (var k in oldKeys) _activeBreakouts.Remove(k);
    }

    /// <summary>
    /// Evaluate for a retest rejection signal.
    /// Called on every 5-min candle close (same as other setups).
    /// </summary>
    public SpecSignalResult? Evaluate(string symbol, IReadOnlyList<Candle> candles, DateTime currentTime)
    {
        var dayKey = $"{symbol}_{currentTime:yyyy-MM-dd}";

        if (!_activeBreakouts.TryGetValue(dayKey, out var breakouts) || breakouts.Count == 0)
            return null;

        if (candles.Count < 3) return null;

        var triggerCandle = candles[candles.Count - 2]; // Retest candle
        var confirmCandle = candles.Last();             // Confirmation candle

        foreach (var bo in breakouts.ToList()) // ToList() to allow modification during iteration
        {
            // Skip if already used or expired
            if (bo.RetestFired) continue;
            if (currentTime > bo.ExpiresAt)
            {
                _logger.LogDebug("[SETUP6] {Symbol} breakout expired: {Level:F0} (expired {Exp:HH:mm})",
                    symbol, bo.BrokenPrice, bo.ExpiresAt);
                continue;
            }

            // === STEP 1: Is price in the retest zone? ===
            var retestZone = Math.Max(bo.OriginalRangeWidth * 0.15m, 5m);

            bool isBullishBreakout = bo.Direction == SignalType.BuyCall;

            bool retestTouched;
            if (isBullishBreakout)
            {
                // Bullish breakout: retest = price dips back toward broken level from above
                retestTouched = triggerCandle.Low <= bo.BrokenPrice + retestZone
                             && triggerCandle.Low >= bo.BrokenPrice - retestZone;
            }
            else
            {
                // Bearish breakout: retest = price rallies back toward broken level from below
                retestTouched = triggerCandle.High >= bo.BrokenPrice - retestZone
                             && triggerCandle.High <= bo.BrokenPrice + retestZone;
            }

            if (!retestTouched)
            {
                continue; // Not retesting this level yet
            }

            // === STEP 2: Retest candle doesn't close back on wrong side ===
            if (isBullishBreakout && triggerCandle.Close < bo.BrokenPrice)
            {
                // Failed retest — price closed below broken level = breakout invalidated
                bo.RetestFired = true; // Don't try again
                _logger.LogDebug("[SETUP6] {Symbol} retest FAILED: closed below {Level:F0}", symbol, bo.BrokenPrice);
                continue;
            }
            if (!isBullishBreakout && triggerCandle.Close > bo.BrokenPrice)
            {
                bo.RetestFired = true;
                _logger.LogDebug("[SETUP6] {Symbol} retest FAILED: closed above {Level:F0}", symbol, bo.BrokenPrice);
                continue;
            }

            // === STEP 2b: Wick rejection — wick >= 1x body in retest direction ===
            decimal rejectionWick;
            if (isBullishBreakout)
            {
                rejectionWick = Math.Min(triggerCandle.Open, triggerCandle.Close) - triggerCandle.Low;
            }
            else
            {
                rejectionWick = triggerCandle.High - Math.Max(triggerCandle.Open, triggerCandle.Close);
            }

            if (rejectionWick < triggerCandle.Body)
            {
                _logger.LogDebug("[SETUP6] {Symbol} retest rejected: wick {Wick:F0} < body {Body:F0}", 
                    symbol, rejectionWick, triggerCandle.Body);
                continue;
            }

            // === STEP 3: Confirmation candle ===
            // Must close in breakout direction with body >= 45%
            if (isBullishBreakout && !confirmCandle.IsBullish)
            {
                _logger.LogDebug("[SETUP6] {Symbol} retest rejected: confirm not bullish", symbol);
                continue;
            }
            if (!isBullishBreakout && !confirmCandle.IsBearish)
            {
                _logger.LogDebug("[SETUP6] {Symbol} retest rejected: confirm not bearish", symbol);
                continue;
            }
            if (confirmCandle.BodyRatio < 0.45m)
            {
                _logger.LogDebug("[SETUP6] {Symbol} retest rejected: confirm body {BR:F2} < 0.45", symbol, confirmCandle.BodyRatio);
                continue;
            }

            // Confirm doesn't make new extreme beyond retest candle
            if (isBullishBreakout && confirmCandle.Low < triggerCandle.Low)
            {
                _logger.LogDebug("[SETUP6] {Symbol} retest rejected: confirm made new low", symbol);
                continue;
            }
            if (!isBullishBreakout && confirmCandle.High > triggerCandle.High)
            {
                _logger.LogDebug("[SETUP6] {Symbol} retest rejected: confirm made new high", symbol);
                continue;
            }

            // === STEP 4: Volume check ===
            bool volumeConfirmed = false;
            if (triggerCandle.Volume > 0 && confirmCandle.Volume > 0)
            {
                volumeConfirmed = confirmCandle.Volume >= triggerCandle.Volume * 1.2m;
            }
            else
            {
                volumeConfirmed = true; // Don't block on missing volume data
            }

            // === BUILD SIGNAL ===
            var entry = confirmCandle.Close;
            
            // SL: beyond retest candle's extreme (tight!)
            var sl = isBullishBreakout ? triggerCandle.Low - 3m : triggerCandle.High + 3m;
            var riskPts = Math.Abs(entry - sl);
            
            // Cap SL at 30pts (retest SL should be tight)
            const decimal MAX_SL = 30m;
            if (riskPts > MAX_SL)
            {
                sl = isBullishBreakout ? entry - MAX_SL : entry + MAX_SL;
                riskPts = MAX_SL;
            }

            if (riskPts <= 0) continue;

            // Target: distance from broken level to original T1, projected from entry
            var target1Distance = Math.Abs(bo.OriginalTarget1 - bo.BrokenPrice);
            var target1 = isBullishBreakout ? entry + target1Distance : entry - target1Distance;
            var target2 = bo.OriginalTarget2;

            // Min R:R 1.5
            var rr = Math.Abs(target1 - entry) / riskPts;
            if (rr < 1.5m)
            {
                // Adjust target to meet minimum
                target1 = isBullishBreakout ? entry + riskPts * 1.5m : entry - riskPts * 1.5m;
                rr = 1.5m;
            }

            // Mark as fired
            bo.RetestFired = true;

            _logger.LogInformation(
                "[SETUP6] {Symbol} RETEST SIGNAL: {Dir} @ {Entry:F0} | Broken level: {Level:F0} | SL: {SL:F0} ({Risk:F0}pts) | T1: {T1:F0} | R:R {RR:F1}",
                symbol, bo.Direction, entry, bo.BrokenPrice, sl, riskPts, target1, rr);

            return new SpecSignalResult
            {
                Symbol = symbol,
                Setup = "Breakout Retest",
                Direction = bo.Direction,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(sl, 2),
                Target1 = Math.Round(target1, 2),
                Target2 = Math.Round(target2, 2),
                WithTrend = true, // By definition — continues the confirmed breakout
                VolumeConfirmed = volumeConfirmed,
                ConfirmationPassed = true,
                DayType = bo.DayType,
                Time = confirmCandle.Timestamp,
                Reason = $"Retest of {bo.BrokenPrice:F0} ({(isBullishBreakout ? "support" : "resistance")}). " +
                         $"Original: {bo.OriginalSetup}. Wick rejection: {rejectionWick:F0}pts. " +
                         $"Risk: {riskPts:F0}pts (tight retest SL)."
            };
        }

        return null;
    }
}

/// <summary>
/// Represents a broken level awaiting retest.
/// Created when Setup 1 (ORB) or Setup 5 (Compression) fires.
/// </summary>
public class BreakoutLevel
{
    public string Symbol { get; set; } = string.Empty;
    public SignalType Direction { get; set; }
    public decimal BrokenPrice { get; set; }       // The level that was broken (rangeHigh or rangeLow)
    public decimal OriginalRangeWidth { get; set; } // Width of the original range
    public decimal OriginalTarget1 { get; set; }
    public decimal OriginalTarget2 { get; set; }
    public string OriginalSetup { get; set; } = string.Empty; // "ORB" or "Compression"
    public string DayType { get; set; } = string.Empty;
    public DateTime SignalTime { get; set; }
    public DateTime ExpiresAt { get; set; }        // 90 min after original signal
    public bool RetestFired { get; set; }          // Only one retest attempt per breakout
}
