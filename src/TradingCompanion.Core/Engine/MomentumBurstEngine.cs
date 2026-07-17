using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Setup 8 — Momentum Burst Scalp (1-min acceleration)
/// 
/// Catches sudden acceleration in an already-moving market — the "5-15 minute
/// sudden move" on expiry/range days.
///
/// Runs on 1-MIN candles (unlike other setups which use 5-min).
///
/// Gates:
/// - Any day type
/// - Time: 9:20 AM - 2:45 PM
/// - CAN fire during dead zone (10:45-12:45) — this is its own volume trigger
/// - Max 2 signals per day, 10-min cooldown between each
///
/// Detection:
/// 1. Track last 5 one-min candles avg range
/// 2. Burst candle: range >= 2.5x avg, body >= 65%, volume >= 2x 20-candle avg
/// 3. Confirmation candle: same direction, retrace <= 35%
///
/// Signal:
/// - SL: burst candle opposite extreme, capped at 18pts
/// - T1: risk x 2, T2: risk x 3.5
/// - Min R:R: 2.0
/// </summary>
public class MomentumBurstEngine
{
    private readonly ILogger<MomentumBurstEngine> _logger;
    
    // Per-symbol tracking for dedup
    private readonly Dictionary<string, MomentumBurstTracker> _trackers = new();

    public MomentumBurstEngine(ILogger<MomentumBurstEngine> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Evaluate 1-min candles for a Momentum Burst signal.
    /// Call on every 1-min candle close.
    /// </summary>
    public SpecSignalResult? Evaluate(string symbol, IReadOnlyList<Candle> candles1Min)
    {
        // Need at least 22 candles (20 for volume avg + 2 for burst + confirm)
        if (candles1Min.Count < 22) return null;

        var current = candles1Min.Last();
        var timeOfDay = current.Timestamp.TimeOfDay;

        // === GATE: Time window 9:20-14:45 ===
        if (timeOfDay < new TimeSpan(9, 20, 0) || timeOfDay >= new TimeSpan(14, 45, 0))
            return null;

        // === GATE: Max 2 signals per day, 10-min cooldown ===
        var dayKey = $"{symbol}_{current.Timestamp:yyyy-MM-dd}";
        var tracker = GetOrCreateTracker(dayKey);
        
        if (tracker.SignalCount >= 2)
        {
            _logger.LogDebug("[SETUP8] {Symbol} blocked: max signals ({Count}/2)", symbol, tracker.SignalCount);
            return null;
        }
        if (tracker.IsInCooldown(current.Timestamp))
        {
            _logger.LogDebug("[SETUP8] {Symbol} blocked: 10-min cooldown active", symbol);
            return null;
        }

        // === STEP 1: Average range of last 5 one-min candles (before trigger+confirm) ===
        var last5 = candles1Min.Skip(candles1Min.Count - 7).Take(5).ToList(); // 5 candles before the last 2
        var avgCandleRange = last5.Average(c => c.Range);
        if (avgCandleRange <= 0) return null;

        // === STEP 2: Burst candle (N-1) ===
        var burstCandle = candles1Min[candles1Min.Count - 2];
        
        // Range >= 2.5x average
        if (burstCandle.Range < avgCandleRange * 2.5m)
        {
            return null; // Silent — happens most candles
        }

        // Body >= 65% (strong directional conviction)
        if (burstCandle.BodyRatio < 0.65m)
        {
            _logger.LogDebug("[SETUP8] {Symbol} burst rejected: body {BR:F2} < 0.65", symbol, burstCandle.BodyRatio);
            return null;
        }

        // Volume >= 2x the 20-candle average
        var last20 = candles1Min.Skip(candles1Min.Count - 22).Take(20).ToList();
        var avgVolume = last20.Average(c => c.Volume);
        bool volumeConfirmed = avgVolume > 0 && burstCandle.Volume >= avgVolume * 2m;
        
        // If volume data is zero (no futures volume), skip volume check but log it
        if (avgVolume <= 0)
        {
            _logger.LogDebug("[SETUP8] {Symbol} no volume data — skipping volume gate", symbol);
            volumeConfirmed = true; // Don't block on missing data
        }
        else if (!volumeConfirmed)
        {
            _logger.LogDebug("[SETUP8] {Symbol} burst rejected: volume {Vol} < 2x avg {Avg:F0}",
                symbol, burstCandle.Volume, avgVolume);
            return null;
        }

        // === STEP 3: Confirmation candle (N) ===
        var confirmCandle = current;

        // Must continue same direction
        bool burstBullish = burstCandle.Close > burstCandle.Open;
        bool confirmBullish = confirmCandle.Close > confirmCandle.Open;
        
        if (burstBullish != confirmBullish)
        {
            _logger.LogDebug("[SETUP8] {Symbol} burst rejected: confirm direction mismatch", symbol);
            return null;
        }

        // Retrace <= 35% of burst candle range
        decimal retrace;
        if (burstBullish)
        {
            retrace = burstCandle.Close - confirmCandle.Low;
        }
        else
        {
            retrace = confirmCandle.High - burstCandle.Close;
        }
        
        var retracePct = burstCandle.Range > 0 ? retrace / burstCandle.Range : 0;
        if (retracePct > 0.35m)
        {
            _logger.LogDebug("[SETUP8] {Symbol} burst rejected: retrace {Pct:P0} > 35%", symbol, retracePct);
            return null;
        }

        // === BUILD SIGNAL ===
        var direction = burstBullish ? SignalType.BuyCall : SignalType.BuyPut;
        var entry = confirmCandle.Close;
        
        // SL = burst candle opposite extreme, CAPPED at 18pts
        const decimal MAX_SL = 18m;
        var rawSl = burstBullish ? burstCandle.Low : burstCandle.High;
        var slDistance = Math.Abs(entry - rawSl);
        var sl = slDistance > MAX_SL
            ? (burstBullish ? entry - MAX_SL : entry + MAX_SL)
            : rawSl;
        
        var riskPts = Math.Abs(entry - sl);
        if (riskPts <= 0) return null;

        // T1 = risk x 2, T2 = risk x 3.5
        var target1 = burstBullish ? entry + riskPts * 2m : entry - riskPts * 2m;
        var target2 = burstBullish ? entry + riskPts * 3.5m : entry - riskPts * 3.5m;

        // Min R:R 2.0
        var rr = Math.Abs(target1 - entry) / riskPts;
        if (rr < 2.0m)
        {
            _logger.LogDebug("[SETUP8] {Symbol} burst rejected: R:R {RR:F1} < 2.0", symbol, rr);
            return null;
        }

        // Record signal
        tracker.SignalCount++;
        tracker.LastSignalTime = current.Timestamp;

        _logger.LogInformation(
            "[SETUP8] {Symbol} MOMENTUM BURST: {Dir} @ {Entry:F0} | Burst range: {BR:F0}pts ({Mult:F1}x avg) | SL: {SL:F0} | T1: {T1:F0} | Vol: {Vol}",
            symbol, direction, entry, burstCandle.Range, burstCandle.Range / avgCandleRange, sl, target1, volumeConfirmed);

        return new SpecSignalResult
        {
            Symbol = symbol,
            Setup = "Momentum Burst",
            Direction = direction,
            Entry = Math.Round(entry, 2),
            StopLoss = Math.Round(sl, 2),
            Target1 = Math.Round(target1, 2),
            Target2 = Math.Round(target2, 2),
            WithTrend = true, // Momentum is always "with trend" by definition
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = true,
            DayType = "Any",
            Time = confirmCandle.Timestamp,
            Reason = $"Momentum Burst {(burstBullish ? "bullish" : "bearish")}. " +
                     $"Burst: {burstCandle.Range:F0}pts ({burstCandle.Range / avgCandleRange:F1}x avg). " +
                     $"Body: {burstCandle.BodyRatio:P0}. Risk: {riskPts:F0}pts."
        };
    }

    private MomentumBurstTracker GetOrCreateTracker(string dayKey)
    {
        if (!_trackers.TryGetValue(dayKey, out var tracker))
        {
            tracker = new MomentumBurstTracker();
            _trackers[dayKey] = tracker;
            
            // Clean old days (keep last 3)
            if (_trackers.Count > 3)
            {
                var oldest = _trackers.Keys.OrderBy(k => k).First();
                _trackers.Remove(oldest);
            }
        }
        return tracker;
    }
}

internal class MomentumBurstTracker
{
    public int SignalCount { get; set; }
    public DateTime LastSignalTime { get; set; } = DateTime.MinValue;

    public bool IsInCooldown(DateTime now) =>
        LastSignalTime != DateTime.MinValue && (now - LastSignalTime).TotalMinutes < 10;
}
