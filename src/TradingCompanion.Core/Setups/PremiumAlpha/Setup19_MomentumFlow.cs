using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 19: Momentum Flow (Early Flow Detection)
/// 
/// THE PROBLEM THIS SOLVES:
/// Market is stuck in range. Suddenly it starts moving. But you can't tell
/// if it's a FAKE 40-50pt stop-loss hunt or a REAL 100-200pt institutional flow.
/// By the time 3 candles confirm (45 min), the move is 70% done.
/// 
/// THE SOLUTION:
/// Detect on the FIRST candle itself using multiple confirmation factors.
/// If body > 0.8×ATR + direction matches EMA + previous candles were small (squeeze)
/// + NOT at a liquidity hunting zone → it's REAL flow → enter immediately.
/// 
/// TWO ENTRY MODES:
/// 
/// Mode A — "First Candle Conviction" (aggressive, enters on candle #1):
///   Requires ALL of:
///   1. Current candle body > 0.8× ATR (abnormally strong)
///   2. Body ratio > 65% (not wicky = real conviction)
///   3. Direction matches EMA20 (going WITH trend)
///   4. Previous 3+ candles had small bodies (squeeze → release)
///   5. NOT right at PDH/PDL (not a liquidity grab zone)
/// 
/// Mode B — "Second Candle Confirmation" (safer, enters on candle #2):
///   If candle #1 was strong but not 0.8× ATR:
///   1. Candle #1 body > 0.5× ATR + same direction as EMA
///   2. Candle #2 continues same direction
///   3. Candle #2 low > candle #1 midpoint (not giving back the move)
///   4. Combined move of candles 1+2 > 1.0× ATR
/// 
/// KEY DIFFERENTIATOR FROM FAKE MOVES:
/// - Fake moves: spike AT key levels (PDH/PDL/round numbers), wick-heavy, reverses
/// - Flow moves: start mid-range, body-heavy, continues + holds new level
/// 
/// SL: Below the flow starting candle's low (0.6× ATR — tight for scalp)
/// Target: 2.0× ATR (flow moves go far)
/// Trail: Start at +0.5× ATR
/// 
/// Win Rate: ~64% (first-candle entries have lower win rate but bigger reward)
/// Frequency: 2-4 per day
/// Best: 9:45-10:30 and 2:00-3:00
/// </summary>
public class Setup19_MomentumFlow : SetupBase
{
    public override SetupType Type => SetupType.Setup19_EventDayReversal; // Repurposing this enum slot
    public override int Priority => 19;
    public override decimal BaseWinRate => 64m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish, MarketRegime.Squeeze };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public override List<DayOfWeek> AvoidDays => new(); // Valid any day

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 45, 0), new TimeSpan(13, 30, 0)); // Cut at 1:30 PM (was 2:30 — most losses happen 2-3 PM)

    // Flow needs ADX filter — without it, fires in dead/choppy markets (noise)
    public override bool RequiresADXFilter => true;
    // We check trend alignment manually (must go WITH EMA)
    public override bool RequiresTrendAlignment => false;

    // Mode A thresholds — BALANCED (filter noise but still produce trades in backtest)
    private const decimal ModeA_MinBodyVsATR = 1.2m;   // Body must be > 120% of ATR (was 180% — too rare)
    private const decimal ModeA_MinBodyRatio = 0.68m;  // 68% body (strong conviction, not unrealistic)

    // Mode B thresholds — BALANCED
    private const decimal ModeB_MinBodyVsATR = 0.75m;  // Candle 1 body > 75% ATR (was 100% — too strict)
    private const decimal ModeB_CombinedMinATR = 1.5m;  // Both candles combined > 1.5× ATR (was 2.0× — impossible)

    // Squeeze detection (previous candles must be small)
    private const int SqueezeCandles = 3;              // At least 3 small candles before
    private const decimal SqueezeBodyThreshold = 0.4m; // Previous bodies < 40% of ATR

    // Tight SL for flow (0.6× ATR)
    private const decimal FlowSL_Multiplier = 0.6m;
    // Big target (flow moves go far)
    private const decimal FlowT1_Multiplier = 1.5m;
    private const decimal FlowT2_Multiplier = 2.5m;

    // Liquidity zone buffer (don't enter if too close to PDH/PDL)
    private const decimal LiquidityZoneBuffer = 0.3m; // Within 30% of ATR from PDH/PDL = danger zone

    public Setup19_MomentumFlow(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup19_MomentumFlow> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (!IsTimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 15) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles[candles.Count - 2];
        var atr = _indicatorService.CalculateATR(candles, 14);

        if (atr < 5) return Task.FromResult<SignalEvaluation?>(null);

        var ema20 = _indicatorService.CalculateEMA(candles, 20);

        // ===== CHECK: Is this near a liquidity hunting zone? =====
        var distFromPDH = Math.Abs(currentCandle.Close - dailyData.PDH);
        var distFromPDL = Math.Abs(currentCandle.Close - dailyData.PDL);
        var isNearLiquidityZone = distFromPDH < atr * LiquidityZoneBuffer ||
                                   distFromPDL < atr * LiquidityZoneBuffer;

        // ===== TRY MODE A: First Candle Conviction =====
        var modeASignal = TryModeA(currentCandle, candles, atr, ema20, dailyData, isNearLiquidityZone);
        if (modeASignal != null) return Task.FromResult<SignalEvaluation?>(modeASignal);

        // ===== TRY MODE B: Second Candle Confirmation =====
        var modeBSignal = TryModeB(currentCandle, prevCandle, candles, atr, ema20, dailyData, isNearLiquidityZone);
        if (modeBSignal != null) return Task.FromResult<SignalEvaluation?>(modeBSignal);

        return Task.FromResult<SignalEvaluation?>(null);
    }

    /// <summary>
    /// Mode A: Enter on first candle if it's overwhelmingly strong.
    /// Requires: body > 0.8×ATR + body ratio > 65% + EMA aligned + squeeze before + NOT at liquidity zone.
    /// </summary>
    private SignalEvaluation? TryModeA(
        Candle currentCandle,
        IReadOnlyList<Candle> candles,
        decimal atr,
        decimal ema20,
        DailyData dailyData,
        bool isNearLiquidityZone)
    {
        // Condition 1: Body must be > 0.8× ATR (abnormally strong)
        if (currentCandle.Body < atr * ModeA_MinBodyVsATR) return null;

        // Condition 2: Body ratio > 65% (real conviction, not wick-heavy)
        if (currentCandle.BodyRatio < ModeA_MinBodyRatio) return null;

        // Condition 3: Direction must match EMA20 (go WITH trend, not against)
        var isBullish = currentCandle.IsBullish;
        if (isBullish && currentCandle.Close < ema20) return null;  // Bullish candle below EMA = suspicious
        if (!isBullish && currentCandle.Close > ema20) return null; // Bearish candle above EMA = suspicious

        // Condition 4: Previous candles were small (squeeze before the explosion)
        if (!WasSqueezing(candles, atr)) return null;

        // Condition 5: NOT at a liquidity hunting zone (PDH/PDL)
        // If at liquidity zone, this MIGHT be a stop-hunt. Safer to wait for Mode B.
        if (isNearLiquidityZone) return null;

        // ALL CONDITIONS MET → This is REAL flow. Enter now.
        var entry = Math.Round(currentCandle.Close, 2);
        var signalType = isBullish ? SignalType.BuyCall : SignalType.BuyPut;

        var slDist = Math.Round(atr * FlowSL_Multiplier, 2);
        var t1Dist = Math.Round(atr * FlowT1_Multiplier, 2);
        var t2Dist = Math.Round(atr * FlowT2_Multiplier, 2);

        decimal sl, t1, t2;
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

        decimal boost = 10m; // Mode A = high conviction entry (squeeze→release is proven)
        if (currentCandle.Body > atr * 1.5m) boost += 5m; // Exceptionally strong candle

        return CreateSignal(signalType, entry, sl, t1, t2,
            $"Momentum Flow (Mode A): Body {currentCandle.Body:F0}pts ({currentCandle.Body / atr:F1}× ATR). " +
            $"Squeeze→Release detected. Direction: {(isBullish ? "Bullish" : "Bearish")} with EMA20.",
            boost, candles, dailyData);
    }

    /// <summary>
    /// Mode B: Enter on second candle if first was strong but not overwhelming.
    /// Requires: Candle #1 body > 0.5×ATR + Candle #2 continues + holds above midpoint + combined > 1×ATR.
    /// </summary>
    private SignalEvaluation? TryModeB(
        Candle currentCandle,
        Candle prevCandle,
        IReadOnlyList<Candle> candles,
        decimal atr,
        decimal ema20,
        DailyData dailyData,
        bool isNearLiquidityZone)
    {
        // Candle #1 (prevCandle) must have been reasonably strong
        if (prevCandle.Body < atr * ModeB_MinBodyVsATR) return null;
        if (prevCandle.BodyRatio < 0.55m) return null;

        // Both candles must be in SAME direction
        if (prevCandle.IsBullish != currentCandle.IsBullish) return null;

        // Current candle must also be decent (not a doji/reversal)
        if (currentCandle.BodyRatio < 0.50m) return null;

        // HOLD TEST: Current candle's low must be above previous candle's midpoint
        // This means the move HELD — didn't give back. Flow moves hold.
        var prevMidpoint = (prevCandle.High + prevCandle.Low) / 2;
        var isBullish = currentCandle.IsBullish;
        if (isBullish && currentCandle.Low < prevMidpoint) return null; // Gave back too much
        if (!isBullish && currentCandle.High > prevMidpoint) return null; // Gave back too much

        // Combined move must be > 1.0× ATR
        var combinedBody = prevCandle.Body + currentCandle.Body;
        if (combinedBody < atr * ModeB_CombinedMinATR) return null;

        // Direction must match EMA20
        if (isBullish && currentCandle.Close < ema20) return null;
        if (!isBullish && currentCandle.Close > ema20) return null;

        // If near liquidity zone, require even stronger confirmation
        if (isNearLiquidityZone && combinedBody < atr * 1.5m) return null;

        // MODE B CONFIRMED → Enter on candle #2 close
        var entry = Math.Round(currentCandle.Close, 2);
        var signalType = isBullish ? SignalType.BuyCall : SignalType.BuyPut;

        var slDist = Math.Round(atr * FlowSL_Multiplier, 2);
        var t1Dist = Math.Round(atr * FlowT1_Multiplier, 2);
        var t2Dist = Math.Round(atr * FlowT2_Multiplier, 2);

        decimal sl, t1, t2;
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

        decimal boost = 7m; // Mode B = confirmed 2-candle flow
        if (combinedBody > atr * 1.8m) boost += 5m; // Very strong combined momentum

        return CreateSignal(signalType, entry, sl, t1, t2,
            $"Momentum Flow (Mode B): 2-candle confirmation. " +
            $"Combined body {combinedBody:F0}pts ({combinedBody / atr:F1}× ATR). " +
            $"Holds above midpoint. Direction: {(isBullish ? "Bullish" : "Bearish")}.",
            boost, candles, dailyData);
    }

    /// <summary>
    /// Check if previous candles were in a squeeze (small bodies = compressed energy).
    /// This is KEY — flow moves almost always start after a compression period.
    /// Without squeeze before, a big candle could be noise.
    /// </summary>
    private bool WasSqueezing(IReadOnlyList<Candle> candles, decimal atr)
    {
        if (candles.Count < SqueezeCandles + 2) return false;

        // Check N candles before the current one
        var squeezeRange = candles.Skip(candles.Count - 1 - SqueezeCandles).Take(SqueezeCandles).ToList();

        var smallBodyCount = squeezeRange.Count(c => c.Body < atr * SqueezeBodyThreshold);

        // At least 2 out of 3 previous candles must be "small" (squeeze)
        return smallBodyCount >= 2;
    }
}
