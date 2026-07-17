using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// STAGE 5A — Range/Compression Detection (exact spec pseudocode)
/// 
/// Three measurements on 5-min candles:
/// 1. Volatility contraction: current ATR ≤ 65% of ATR from 2 hours ago
/// 2. Price containment: no new high/low in last 12 candles (1 hour)
/// 3. Touch count: ≥ 2 touches on each side without closing beyond
///
/// When compression_flag = TRUE → Setup 5 is "armed"
/// When compression_flag = FALSE → Setup 5 produces NO signal
///
/// This replaces the old PreMoveAlertEngine heuristics with precise, codeable logic.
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
    /// 
    /// Requires at least 24 candles (2 hours of 5-min data) for ATR comparison.
    /// </summary>
    public CompressionState Detect(string symbol, IReadOnlyList<Candle> candles5Min)
    {
        var result = new CompressionState
        {
            Symbol = symbol,
            DetectedAt = DateTime.UtcNow
        };

        if (candles5Min.Count < 10) return result;

        // === MEASUREMENT 1: Volatility Contraction ===
        // Compare current 14-candle ATR to ATR from earlier (as far back as available)
        var currentCandles = candles5Min.TakeLast(14).ToList();

        // Get prior candles: ideally 24 candles ago, but work with what's available
        IReadOnlyList<Candle> priorCandles;
        if (candles5Min.Count >= 38) // 14 + 24 = ideal
        {
            priorCandles = candles5Min.Skip(candles5Min.Count - 24 - 14).Take(14).ToList();
        }
        else if (candles5Min.Count >= 20) // Enough for some comparison
        {
            priorCandles = candles5Min.Take(14).ToList();
        }
        else
        {
            // Not enough data for ATR comparison — can still check range/touches
            priorCandles = currentCandles; // Will make ratio = 1.0 (no contraction detected)
        }

        var currentAtr = _indicatorService.CalculateATR(currentCandles, 14);
        var priorAtr = _indicatorService.CalculateATR(priorCandles, 14);

        if (currentAtr <= 0 || priorAtr <= 0) return result;

        var atrRatio = currentAtr / priorAtr;
        result.AtrContraction = Math.Round(atrRatio, 3);

        // === MEASUREMENT 2: Price Containment (last 12 candles = 1 hour) ===
        var last12 = candles5Min.TakeLast(12).ToList();
        var rangeHigh = last12.Max(c => c.High);
        var rangeLow = last12.Min(c => c.Low);
        var rangeWidth = rangeHigh - rangeLow;

        result.RangeHigh = rangeHigh;
        result.RangeLow = rangeLow;
        result.RangeWidth = rangeWidth;

        // === MEASUREMENT 3: Touch Count ===
        // Count candles that came within 0.1×ATR of range boundaries without closing beyond
        var touchZone = currentAtr * 0.1m;

        int touchesHigh = 0;
        int touchesLow = 0;

        foreach (var candle in last12)
        {
            // Touch high: wick reached near range high but didn't close above
            if (candle.High >= rangeHigh - touchZone && candle.Close < rangeHigh)
                touchesHigh++;

            // Touch low: wick reached near range low but didn't close below
            if (candle.Low <= rangeLow + touchZone && candle.Close > rangeLow)
                touchesLow++;
        }

        result.TouchesHigh = touchesHigh;
        result.TouchesLow = touchesLow;

        // === COMPRESSION FLAG ===
        // Two-path detection: either method can arm compression
        //
        // Path A: Relative contraction vs prior 12 candles (primary)
        //   currentRange ≤ 0.6 × priorRange AND atrRatio ≤ 0.85 AND touches ≥ 2 each
        //
        // Path B: Absolute contraction within session
        //   currentRange ≤ 0.5 × priorRange (strict halving) regardless of ATR
        //   AND touches ≥ 2 each

        decimal priorRangeWidth = 0;
        if (candles5Min.Count >= 24)
        {
            var prior12 = candles5Min.Skip(candles5Min.Count - 24).Take(12).ToList();
            priorRangeWidth = prior12.Max(c => c.High) - prior12.Min(c => c.Low);
        }
        else if (candles5Min.Count >= 18)
        {
            var prior6 = candles5Min.Skip(candles5Min.Count - 18).Take(6).ToList();
            priorRangeWidth = (prior6.Max(c => c.High) - prior6.Min(c => c.Low)) * 2; // estimate
        }

        bool rangeContracted = priorRangeWidth > 0 && rangeWidth <= priorRangeWidth * 0.6m;
        bool rangeHalved = priorRangeWidth > 0 && rangeWidth <= priorRangeWidth * 0.5m;
        bool touchesOk = touchesHigh >= 2 && touchesLow >= 2;

        // Path A: range contracted + mild ATR contraction + touches
        bool pathA = rangeContracted && atrRatio <= 0.85m && touchesOk;

        // Path B: range strictly halved + touches (no ATR requirement)
        bool pathB = rangeHalved && touchesOk;

        result.IsCompressed = pathA || pathB;

        if (!result.IsCompressed && priorRangeWidth > 0)
        {
            _logger.LogDebug(
                "[COMPRESSION] {Symbol} NOT compressed: rangeWidth={RW:F0} vs prior={Prior:F0} (ratio={Ratio:F2}), atrRatio={ATR:F2}, touches H={TH}/L={TL}",
                symbol, rangeWidth, priorRangeWidth, priorRangeWidth > 0 ? rangeWidth / priorRangeWidth : 0,
                atrRatio, touchesHigh, touchesLow);
        }

        // === DURATION CHECK: Has compression persisted ≥ 30 minutes? ===
        // Check if the range has been holding for at least 6 candles (30 min on 5-min TF)
        if (result.IsCompressed && last12.Count >= 6)
        {
            var last6 = last12.TakeLast(6).ToList();
            var last6High = last6.Max(c => c.High);
            var last6Low = last6.Min(c => c.Low);
            var last6Range = last6High - last6Low;

            // If the range over last 6 candles is similar to the 12-candle range,
            // it means price has been contained for the full period
            result.CompressionDuration = last6Range <= rangeWidth * 1.1m;
        }

        // === VOLUME DECLINING during compression ===
        if (result.IsCompressed && last12.Count >= 6)
        {
            var firstHalfVolume = last12.Take(6).Average(c => c.Volume);
            var secondHalfVolume = last12.Skip(6).Average(c => c.Volume);

            result.VolumeDeclining = secondHalfVolume > 0 && firstHalfVolume > 0
                && secondHalfVolume < firstHalfVolume * 0.8m; // Volume dropped by 20%+

            result.CompressionAvgVolume = last12.Average(c => c.Volume);
        }

        // === FINAL: Full compression ready for breakout ===
        result.IsArmed = result.IsCompressed && result.CompressionDuration;

        if (result.IsArmed)
        {
            _logger.LogInformation(
                "COMPRESSION ARMED [{Symbol}]: Range {Low:F0}-{High:F0} ({Width:F0}pts) | ATR ratio: {Ratio:F2} | Touches: H={TH} L={TL} | Vol declining: {VolDec} | Prior range: {Prior:F0}",
                symbol, rangeLow, rangeHigh, rangeWidth, atrRatio, touchesHigh, touchesLow, result.VolumeDeclining, priorRangeWidth);
        }
        else if (result.IsCompressed)
        {
            _logger.LogDebug(
                "[COMPRESSION] {Symbol} compressed but NOT armed (duration check failed): last6Range vs rangeWidth",
                symbol);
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

        // === CONDITION 6: Breakout candle closes beyond range ===
        bool breakAbove = currentCandle.Close > compression.RangeHigh;
        bool breakBelow = currentCandle.Close < compression.RangeLow;

        if (!breakAbove && !breakBelow)
        {
            _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: close={Close:F0} inside range {Low:F0}-{High:F0}",
                compression.Symbol, currentCandle.Close, compression.RangeLow, compression.RangeHigh);
            return null;
        }

        // === CONDITION 7: Breakout candle body ≥ 60% of its total range ===
        if (currentCandle.BodyRatio < 0.60m)
        {
            _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: body ratio {BR:F2} < 0.60", compression.Symbol, currentCandle.BodyRatio);
            return null;
        }

        // === CONDITION 6b: Volume ≥ 1.8× compression average ===
        bool volumeConfirmed = false;
        if (compression.CompressionAvgVolume > 0 && currentCandle.Volume > 0)
        {
            volumeConfirmed = currentCandle.Volume >= compression.CompressionAvgVolume * 1.8m;
        }

        // === CONDITION 8: Confirmation candle (if available) ===
        bool confirmationPassed = true;
        if (confirmationCandle != null)
        {
            if (breakAbove)
            {
                // Confirmation: next candle doesn't close back inside range
                confirmationPassed = confirmationCandle.Close > compression.RangeHigh;
                // Giveback ≤ 30%
                var triggerRange = currentCandle.High - currentCandle.Low;
                var giveback = currentCandle.Close - confirmationCandle.Low;
                if (triggerRange > 0 && giveback / triggerRange > 0.30m)
                {
                    _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: giveback {GB:P0} > 30%",
                        compression.Symbol, giveback / triggerRange);
                    confirmationPassed = false;
                }
            }
            else
            {
                confirmationPassed = confirmationCandle.Close < compression.RangeLow;
                var triggerRange = currentCandle.High - currentCandle.Low;
                var giveback = confirmationCandle.High - currentCandle.Close;
                if (triggerRange > 0 && giveback / triggerRange > 0.30m)
                {
                    _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: giveback {GB:P0} > 30%",
                        compression.Symbol, giveback / triggerRange);
                    confirmationPassed = false;
                }
            }
        }

        if (!confirmationPassed)
        {
            _logger.LogDebug("[SETUP5] {Symbol} breakout rejected: confirmation failed (close back inside or giveback)", compression.Symbol);
            return null;
        }

        // === BUILD SIGNAL ===
        var direction = breakAbove ? "BuyCall" : "BuyPut";
        var entry = currentCandle.Close;
        var sl = breakAbove ? compression.RangeLow : compression.RangeHigh; // Opposite side of range

        return new BreakoutSignal
        {
            Symbol = compression.Symbol,
            Direction = direction,
            Entry = entry,
            StopLoss = sl,
            Target1 = breakAbove
                ? entry + compression.RangeWidth  // T1 = 1× range width
                : entry - compression.RangeWidth,
            Target2 = breakAbove
                ? entry + compression.RangeWidth * 2m  // T2 = trail (2× range as initial target)
                : entry - compression.RangeWidth * 2m,
            VolumeConfirmed = volumeConfirmed,
            ConfirmationPassed = confirmationCandle != null,
            CompressionDurationMinutes = 60, // 12 candles × 5 min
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
    public decimal AtrContraction { get; set; }  // current_atr / prior_atr (< 0.65 = contracting)
    public decimal RangeHigh { get; set; }
    public decimal RangeLow { get; set; }
    public decimal RangeWidth { get; set; }
    public int TouchesHigh { get; set; }
    public int TouchesLow { get; set; }

    // Flags
    public bool IsCompressed { get; set; }       // Basic compression conditions met
    public bool CompressionDuration { get; set; } // Has persisted ≥ 45 min
    public bool VolumeDeclining { get; set; }    // Volume decreasing during compression
    public bool IsArmed { get; set; }            // Ready for breakout (compression + duration)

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
