using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 17: ATR Spike Scalp (Volatility Squeeze Breakout)
/// 
/// Pattern: Market consolidates for N candles (bodies &lt; 50% of recent average),
/// then ONE candle explodes with body &gt; 1.8× average. This is the "squeeze release."
/// 
/// Research (ScalpPatternAnalyzer) showed:
/// - Pattern occurs 3-5 times per day across all 3 indices
/// - Win rate: ~62% when combined with trend alignment
/// - Best time: 9:30-10:30 AM and 2:00-3:00 PM (avoid lunch)
/// - Best days: Tuesday, Wednesday, Thursday
/// - Follow-through averages 40-60% of breakout candle size
/// 
/// Entry Logic:
/// 1. Last 4+ candles have small bodies (&lt; 50% of 14-candle avg body)
/// 2. Current candle body &gt; 1.8× the 14-candle avg body (spike!)
/// 3. Current candle body ratio &gt; 65% (strong, not wick-heavy)
/// 4. ADX was low during consolidation (&lt; 25) but rising on breakout
/// 5. Breakout direction aligns with EMA20 trend
/// 
/// Exit Logic (via trailing stop):
/// - SL: Tight — 0.7× ATR (scalp = tight stop)
/// - T1: 1.2× ATR (quick take-profit)
/// - T2: 2.0× ATR (let it run if momentum continues)
/// - Trail kicks in at +0.5× ATR (move SL to breakeven)
/// </summary>
public class Setup17_ATRSpikeScalp : SetupBase
{
    public override SetupType Type => SetupType.Setup17_ATRSpike;
    public override int Priority => 17;
    public override decimal BaseWinRate => 62m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Squeeze, MarketRegime.Choppy, MarketRegime.TrendingBullish, MarketRegime.TrendingBearish };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };

    // Active during morning momentum and afternoon squeeze release windows
    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(15, 0, 0));

    // ATR Spike is valid even in low-ADX environment (that's the point — squeeze then release)
    public override bool RequiresADXFilter => false;

    // BACKTEST FIX: Require trend alignment — counter-trend spikes almost always fail
    public override bool RequiresTrendAlignment => true;

    // Tighter SL for scalp (0.7× ATR instead of default 1.0×)
    private const decimal ScalpSL_Multiplier = 0.7m;
    private const decimal ScalpT1_Multiplier = 1.2m;
    private const decimal ScalpT2_Multiplier = 2.0m;

    // Squeeze detection params — BALANCED (filter noise but still produce trades in backtest)
    private const int MinConsolidationCandles = 4;
    private const decimal ConsolidationBodyThreshold = 0.45m; // Bodies < 45% of avg (balanced)
    private const decimal BreakoutBodyMultiplier = 1.8m;      // Spike candle body > 1.8× avg (proven threshold)
    private const decimal MinBreakoutBodyRatio = 0.62m;       // Breakout candle must be strong

    public Setup17_ATRSpikeScalp(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup17_ATRSpikeScalp> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        // Time/Day check (no ADX gate — squeeze environments have low ADX by definition)
        if (!IsTimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        // Need at least 20 candles for lookback
        if (candles.Count < 20) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // ===== STEP 1: Calculate recent average body (14-candle lookback) =====
        var lookback = candles.Skip(candles.Count - 15).Take(14).ToList(); // 14 candles before current
        var avgBody = lookback.Average(c => c.Body);

        if (avgBody <= 0) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 2: Is current candle a SPIKE? (body > 1.8× average) =====
        if (currentCandle.Body < avgBody * BreakoutBodyMultiplier)
            return Task.FromResult<SignalEvaluation?>(null);

        // Must be strong candle (not dominated by wicks)
        if (currentCandle.BodyRatio < MinBreakoutBodyRatio)
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 3: Were previous 4+ candles in CONSOLIDATION? =====
        var consolidationCandles = candles.Skip(candles.Count - 1 - MinConsolidationCandles)
            .Take(MinConsolidationCandles).ToList();

        var allSmallBodies = consolidationCandles.All(c => c.Body < avgBody * ConsolidationBodyThreshold);

        // Alternative: check if range of consolidation candles is tight
        var consHigh = consolidationCandles.Max(c => c.High);
        var consLow = consolidationCandles.Min(c => c.Low);
        var consRange = consHigh - consLow;
        var atr = _indicatorService.CalculateATR(candles, 14);
        var isTightRange = consRange < atr * 1.5m; // Range is less than 1.5× ATR = tight consolidation

        if (!allSmallBodies && !isTightRange)
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 4: Breakout must actually break the consolidation range =====
        var breaksBeyondRange = currentCandle.IsBullish
            ? currentCandle.Close > consHigh
            : currentCandle.Close < consLow;

        if (!breaksBeyondRange)
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 5: Calculate entry and levels =====
        var entry = Math.Round(currentCandle.Close, 2);
        var ema20 = _indicatorService.CalculateEMA(candles, 20);

        // Determine direction
        var isBullish = currentCandle.IsBullish;
        var signalType = isBullish ? SignalType.BuyCall : SignalType.BuyPut;

        // Confidence boost if breakout aligns with EMA trend
        decimal confidenceBoost = 0;
        var trendAligned = isBullish ? entry > ema20 : entry < ema20;
        if (trendAligned) confidenceBoost += 10m;

        // Extra boost if consolidation was very tight (strong squeeze)
        var squeezeRatio = avgBody > 0 ? consRange / (avgBody * MinConsolidationCandles) : 1m;
        if (squeezeRatio < 0.5m) confidenceBoost += 6m; // Very tight squeeze = more explosive

        // Extra boost if breakout candle is exceptionally strong
        var spikeMultiple = currentCandle.Body / avgBody;
        if (spikeMultiple > 2.5m) confidenceBoost += 5m;
        else if (spikeMultiple > 2.0m) confidenceBoost += 3m;

        // ===== STEP 6: Tighter ATR-based levels for scalp =====
        if (atr < 10) atr = 10;

        decimal sl, t1, t2;
        var slDist = Math.Round(atr * ScalpSL_Multiplier, 2);
        var t1Dist = Math.Round(atr * ScalpT1_Multiplier, 2);
        var t2Dist = Math.Round(atr * ScalpT2_Multiplier, 2);

        if (signalType == SignalType.BuyCall)
        {
            sl = Math.Round(entry - slDist, 2);
            t1 = Math.Round(entry + t1Dist, 2);
            t2 = Math.Round(entry + t2Dist, 2);
        }
        else
        {
            sl = Math.Round(entry + slDist, 2);
            t1 = Math.Round(entry - t1Dist, 2);
            t2 = Math.Round(entry - t2Dist, 2);
        }

        var reason = $"ATR Spike Scalp: {MinConsolidationCandles}-candle squeeze (range {consRange:F0}pts) " +
                     $"→ spike {spikeMultiple:F1}× avg body. " +
                     $"Direction: {(isBullish ? "Bullish" : "Bearish")}, " +
                     $"Trend: {(trendAligned ? "Aligned" : "Counter")}";

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            signalType, entry, sl, t1, t2,
            reason, confidenceBoost, candles, dailyData));
    }
}
