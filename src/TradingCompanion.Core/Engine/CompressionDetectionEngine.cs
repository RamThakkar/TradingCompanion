using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// STAGE 5A — Range/Compression Detection
/// 
/// REWRITTEN: Previous version never detected compression because it compared
/// current 12 candles to prior 12 candles — but gradual compression means both
/// windows have similar ranges.
///
/// NEW APPROACH: Compare current consolidation range against the SESSION's
/// prior trending move. Compression = price trapped in a narrow band after
/// a directional move.
///
/// Detection logic:
/// 1. Find the session's maximum range (first 2 hours of trading)
/// 2. Measure current 8-candle range (40 min window — tighter = faster detection)
/// 3. If current range ≤ 40% of session max range → price is compressing
/// 4. Verify with touch count (≥ 2 each side) → confirms it's a RANGE not a drift
/// 5. Duration: must hold for ≥ 6 candles (30 min)
///
/// When IsArmed = TRUE → Setup 5 breakout can fire
/// </summary>
public class CompressionDetectionEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<CompressionDetectionEngine> _logger;

    public CompressionDetectionEngine(
        ITechnicalIndicatorService indicatorService,
        ILogger<CompressionDetectionEngine> logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Detect if market is in a compression/range state.
    /// Call on every 5-min candle close.
    /// </summary>
    public CompressionState Detect(string symbol, IReadOnlyList<Candle> candles5Min)
    {
        var result = new CompressionState
        {
            Symbol = symbol,
            DetectedAt = candles5Min.Last().Timestamp // Use candle time (works in both live and backtest)
        };

        // Need at least 20 candles (~1.5 hours) to have a reference move + compression window
        if (candles5Min.Count < 20) return result;

        // === STEP 1: Session Reference Range ===
        // Use the WIDEST range seen in any 12-candle (1-hour) window across the session.
        // This represents the "normal volatility" for this session.
        // Scan sliding windows of 12 candles across all available data.
        decimal sessionMaxRange = 0;
        int windowSize = 12;
        
        // Only look at windows that ended BEFORE the current compression window
        // Current window = last 8 candles, so reference = everything before that
        int refEnd = candles5Min.Count - 8;
        
        for (int w = 0; w <= refEnd - windowSize && w < refEnd; w++)
        {
            var window = candles5Min.Skip(w).Take(windowSize).ToList();
            var wRange = window.Max(c => c.High) - window.Min(c => c.Low);
            if (wRange > sessionMaxRange)
                sessionMaxRange = wRange;
        }

        // Fallback: if not enough history for sliding window, use first available chunk
        if (sessionMaxRange <= 0 && candles5Min.Count >= 12)
        {
            var firstChunk = candles5Min.Take(12).ToList();
            sessionMaxRange = firstChunk.Max(c => c.High) - firstChunk.Min(c => c.Low);
        }

        if (sessionMaxRange <= 0) return result;

        // === STEP 2: Current Compression Window (last 8 candles = 40 min) ===
        // Using 8 instead of 12 for faster detection — compression often lasts only 30-45 min
        var compressionWindow = candles5Min.TakeLast(8).ToList();
        var rangeHigh = compressionWindow.Max(c => c.High);
        var rangeLow = compressionWindow.Min(c => c.Low);
        var rangeWidth = rangeHigh - rangeLow;

        result.RangeHigh = rangeHigh;
        result.RangeLow = rangeLow;
        result.RangeWidth = rangeWidth;

        // === STEP 3: Compression Ratio ===
        // How much has the range contracted relative to session's max move?
        var compressionRatio = rangeWidth / sessionMaxRange;
        result.AtrContraction = Math.Round(compressionRatio, 3); // Reusing field: now = range ratio

        // === STEP 4: Touch Count ===
        // Count candles touching the boundaries — confirms price is BOUNCING
        // within the range (not just drifting in one direction)
        var touchZone = rangeWidth * 0.15m; // 15% of range width as touch zone
        if (touchZone < 3) touchZone = 3; // Minimum 3 pts for NIFTY

        int touchesHigh = 0;
        int touchesLow = 0;

        foreach (var candle in compressionWindow)
        {
            if (candle.High >= rangeHigh - touchZone)
                touchesHigh++;
            if (candle.Low <= rangeLow + touchZone)
                touchesLow++;
        }

        result.TouchesHigh = touchesHigh;
        result.TouchesLow = touchesLow;

        // === STEP 5: Compression Detection ===
        // Path A: Range ≤ 40% of session max AND touches on both sides
        //         This catches the classic "big move → tight consolidation" pattern
        bool pathA = compressionRatio <= 0.40m && touchesHigh >= 2 && touchesLow >= 2;

        // Path B: Range ≤ 50% of session max AND ≥ 3 touches each side (very tight bounce)
        //         More lenient on ratio but stricter on price behavior
        bool pathB = compressionRatio <= 0.50m && touchesHigh >= 3 && touchesLow >= 3;

        // Path C: Absolute narrow range (≤ 50 pts on NIFTY) with touches
        //         Catches compression even on low-ATR days
        bool pathC = rangeWidth <= 50m && touchesHigh >= 2 && touchesLow >= 2
                     && compressionRatio <= 0.60m;

        result.IsCompressed = pathA || pathB || pathC;

        if (!result.IsCompressed)
        {
            _logger.LogDebug(
                "[COMPRESSION] {Symbol} NOT compressed: range={RW:F0}pts, sessionMax={Max:F0}pts, ratio={Ratio:F2}, touches H={TH}/L={TL}",
                symbol, rangeWidth, sessionMaxRange, compressionRatio, touchesHigh, touchesLow);
        }

        // === STEP 6: Duration Check ===
        // Compression must persist: last 6 candles should stay within similar range
        if (result.IsCompressed)
        {
            var last6 = compressionWindow.TakeLast(6).ToList();
            var last6High = last6.Max(c => c.High);
            var last6Low = last6.Min(c => c.Low);
            var last6Range = last6High - last6Low;

            // Last 6 candles should have range ≤ 120% of the 8-candle range
            // (allows slight expansion but confirms containment)
            result.CompressionDuration = last6Range <= rangeWidth * 1.2m;
            
            if (!result.CompressionDuration)
            {
                _logger.LogDebug(
                    "[COMPRESSION] {Symbol} compressed but duration failed: last6Range={L6:F0} > rangeWidth*1.2={Limit:F0}",
                    symbol, last6Range, rangeWidth * 1.2m);
            }
        }

        // === STEP 7: Volume Check (optional — strengthens signal but not required) ===
        if (result.IsCompressed && compressionWindow.Count >= 6)
        {
            var firstHalfVol = compressionWindow.Take(4).Average(c => c.Volume);
            var secondHalfVol = compressionWindow.Skip(4).Average(c => c.Volume);

            result.VolumeDeclining = secondHalfVol > 0 && firstHalfVol > 0
                && secondHalfVol < firstHalfVol * 0.85m;

            result.CompressionAvgVolume = compressionWindow.Average(c => c.Volume);
        }

        // === FINAL: Armed = compressed + duration holds + range not too wide ===
        // Max range 80pts for NIFTY — wider ranges have unacceptable SL (100+ pts)
        const decimal MAX_COMPRESSION_RANGE = 80m;
        result.IsArmed = result.IsCompressed && result.CompressionDuration 
                         && rangeWidth <= MAX_COMPRESSION_RANGE;

        if (result.IsArmed)
        {
            var pathUsed = pathA ? "A(≤40%)" : pathB ? "B(≤50%+touches)" : "C(≤50pts)";
            _logger.LogInformation(
                "COMPRESSION ARMED [{Symbol}]: Range {Low:F0}-{High:F0} ({Width:F0}pts) | Session max: {Max:F0}pts | Ratio: {Ratio:F2} | Path: {Path} | Touches: H={TH} L={TL} | Vol declining: {VolDec}",
                symbol, rangeLow, rangeHigh, rangeWidth, sessionMaxRange, compressionRatio, pathUsed, touchesHigh, touchesLow, result.VolumeDeclining);
        }

        return result;
    }

    /// <summary>
    /// Check if the current candle is a BREAKOUT from the compression range.
    /// Call this AFTER Detect() returns IsArmed = true.
    /// </summary>
    public BreakoutSignal? CheckBreakout(
        CompressionState compression,
        Candle currentCandle,
        Candle? confirmationCandle,
        decimal currentAtr)
    {
        if (!compression.IsArmed)
        {
            return null;
        }
        if (currentAtr <= 0)
        {
            _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: ATR <= 0", compression.Symbol);
            return null;
        }

        // === CONDITION 1: Breakout candle closes beyond range ===
        bool breakAbove = currentCandle.Close > compression.RangeHigh;
        bool breakBelow = currentCandle.Close < compression.RangeLow;

        if (!breakAbove && !breakBelow)
        {
            return null; // Silent — happens every candle until breakout
        }

        // === CONDITION 2: Breakout candle has conviction (body ≥ 50%) ===
        // Lowered from 60% — a strong close beyond range is sufficient
        if (currentCandle.BodyRatio < 0.50m)
        {
            _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: body ratio {BR:F2} < 0.50", compression.Symbol, currentCandle.BodyRatio);
            return null;
        }

        // === CONDITION 3: Volume surge (if volume data available) ===
        bool volumeConfirmed = false;
        if (compression.CompressionAvgVolume > 0 && currentCandle.Volume > 0)
        {
            volumeConfirmed = currentCandle.Volume >= compression.CompressionAvgVolume * 1.5m;
        }

        // === CONDITION 4: Confirmation candle (if available) ===
        bool confirmationPassed = true;
        if (confirmationCandle != null)
        {
            if (breakAbove)
            {
                confirmationPassed = confirmationCandle.Close > compression.RangeHigh;
                var triggerRange = currentCandle.High - currentCandle.Low;
                var giveback = currentCandle.Close - confirmationCandle.Low;
                if (triggerRange > 0 && giveback / triggerRange > 0.40m)
                {
                    _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: giveback {GB:P0} > 40%",
                        compression.Symbol, giveback / triggerRange);
                    confirmationPassed = false;
                }
            }
            else
            {
                confirmationPassed = confirmationCandle.Close < compression.RangeLow;
                var triggerRange = currentCandle.High - currentCandle.Low;
                var giveback = confirmationCandle.High - currentCandle.Close;
                if (triggerRange > 0 && giveback / triggerRange > 0.40m)
                {
                    _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: giveback {GB:P0} > 40%",
                        compression.Symbol, giveback / triggerRange);
                    confirmationPassed = false;
                }
            }
        }

        if (!confirmationPassed)
        {
            _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: confirmation failed", compression.Symbol);
            return null;
        }

        // === BUILD SIGNAL ===
        var direction = breakAbove ? "BuyCall" : "BuyPut";
        var entry = currentCandle.Close;
        
        // SL = opposite side of range, but CAPPED at 50pts max
        // Wide SL (100+ pts) is unacceptable for options trading
        const decimal MAX_SL_POINTS = 50m;
        var rawSl = breakAbove ? compression.RangeLow : compression.RangeHigh;
        var slDistance = Math.Abs(entry - rawSl);
        var sl = slDistance > MAX_SL_POINTS
            ? (breakAbove ? entry - MAX_SL_POINTS : entry + MAX_SL_POINTS)
            : rawSl;
        
        // Target = 1× range width (minimum 1.5 R:R)
        var riskPts = Math.Abs(entry - sl);
        var target1Pts = Math.Max(compression.RangeWidth, riskPts * 1.5m);

        return new BreakoutSignal
        {
            Symbol = compression.Symbol,
            Direction = direction,
            Entry = entry,
            StopLoss = sl,
            Target1 = breakAbove ? entry + target1Pts : entry - target1Pts,
            Target2 = breakAbove
                ? entry + target1Pts * 2m
                : entry - target1Pts * 2m,
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = confirmationCandle != null,
            CompressionDurationMinutes = 40,
            RangeWidth = compression.RangeWidth,
            Time = currentCandle.Timestamp
        };
    }
}

/// <summary>Compression state — result of Stage 5A detection.</summary>
public class CompressionState
{
    public string Symbol { get; set; } = string.Empty;
    public DateTime DetectedAt { get; set; }

    // Measurements
    public decimal AtrContraction { get; set; }  // Now = compressionRatio (range / sessionMax)
    public decimal RangeHigh { get; set; }
    public decimal RangeLow { get; set; }
    public decimal RangeWidth { get; set; }
    public int TouchesHigh { get; set; }
    public int TouchesLow { get; set; }

    // Flags
    public bool IsCompressed { get; set; }
    public bool CompressionDuration { get; set; }
    public bool VolumeDeclining { get; set; }
    public bool IsArmed { get; set; }

    // Volume reference for breakout comparison
    public decimal CompressionAvgVolume { get; set; }
}

/// <summary>Breakout signal from compression range.</summary>
public class BreakoutSignal
{
    public string Symbol { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public decimal Entry { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public bool VolumeConfirmed { get; set; }
    public bool ConfirmationPassed { get; set; }
    public int CompressionDurationMinutes { get; set; }
    public decimal RangeWidth { get; set; }
    public DateTime Time { get; set; }

    public decimal RiskPoints => Math.Abs(Entry - StopLoss);
    public decimal RewardPoints => Math.Abs(Target1 - Entry);
    public decimal RiskReward => RiskPoints > 0 ? Math.Round(RewardPoints / RiskPoints, 1) : 0;
}
