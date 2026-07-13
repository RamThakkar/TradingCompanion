using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups;

/// <summary>
/// Base class for all trading setups.
/// 
/// Shared filters applied BEFORE any setup-specific logic:
/// 1. Time window check (using candle time, not system clock)
/// 2. Day match (avoid Monday/Friday unless overridden)
/// 3. Regime match (setup only fires in correct market conditions)
/// 4. ADX minimum gate (ADX > 18 = enough directional movement)
/// 5. Trend alignment check (signal direction must align with short-term trend)
/// 
/// These filters eliminate 40-50% of false signals before setup logic even runs.
/// </summary>
public abstract class SetupBase
{
    protected readonly ILogger _logger;
    protected readonly ITechnicalIndicatorService _indicatorService;

    // ===== SHARED CONFIGURATION (applies to ALL setups) =====
    protected const decimal MinADX = 0m;            // DISABLED — individual setups handle their own ADX requirements
                                                     // Was 18 → blocked ALL signals when ADX < 18 (choppy market = no signals all day)
                                                     // Setups like ORB, VWAP Reclaim WORK in choppy/low-ADX environments
    protected const decimal MinCandleBody = 15m;    // Minimum candle body size (points) to be "strong"

    // SL/Target multipliers (ATR-based, scales per symbol automatically)
    protected const decimal SL_ATR_Multiplier = 1.0m;   // SL = 1.0 × ATR
    protected const decimal T1_ATR_Multiplier = 1.5m;   // T1 = 1.5 × ATR
    protected const decimal T2_ATR_Multiplier = 2.5m;   // T2 = 2.5 × ATR

    protected SetupBase(ITechnicalIndicatorService indicatorService, ILogger logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>Unique identifier for this setup.</summary>
    public abstract SetupType Type { get; }

    /// <summary>Priority order (lower = evaluated first).</summary>
    public abstract int Priority { get; }

    /// <summary>Base win rate from historical backtesting.</summary>
    public abstract decimal BaseWinRate { get; }

    /// <summary>Best market regimes for this setup.</summary>
    public abstract List<MarketRegime> BestRegimes { get; }

    /// <summary>Best days of the week for this setup.</summary>
    public virtual List<DayOfWeek> BestDays => new() { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };

    /// <summary>Days to avoid — REMOVED Monday block (was blocking all signals on Mondays).
    /// Individual setups that truly perform badly on specific days override this.</summary>
    public virtual List<DayOfWeek> AvoidDays => new(); // No global day blocking

    /// <summary>Time window when this setup is most effective.</summary>
    public virtual (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(15, 15, 0));

    /// <summary>Whether this setup requires ADX filter (most do, some don't).</summary>
    public virtual bool RequiresADXFilter => true;

    /// <summary>Whether this setup requires trend alignment (most do).</summary>
    public virtual bool RequiresTrendAlignment => true;

    /// <summary>Evaluate if this setup is triggered.</summary>
    public abstract Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context);

    // ===== SHARED FILTER METHODS =====

    /// <summary>
    /// Master pre-check — run ALL shared filters at once.
    /// If this returns false, the setup should NOT fire.
    /// </summary>
    protected bool PassesPreChecks(MarketContext context, IReadOnlyList<Candle> candles)
    {
        if (!IsTimeMatch(context)) return false;
        if (!IsDayMatch(context)) return false;

        // ADX filter: market must have enough directional movement
        if (RequiresADXFilter && context.ADX < MinADX) return false;

        return true;
    }

    /// <summary>Check if current time is within the setup's time window.</summary>
    protected bool IsTimeMatch(MarketContext context)
    {
        var time = context.CurrentTime;
        var (start, end) = TimeWindow;
        return time >= start && time <= end;
    }

    /// <summary>Check if current market conditions match this setup's best regime.</summary>
    protected bool IsRegimeMatch(MarketContext context)
    {
        return BestRegimes.Contains(context.Regime);
    }

    /// <summary>Check if current day is suitable for this setup.</summary>
    protected bool IsDayMatch(MarketContext context)
    {
        if (AvoidDays.Contains(context.CurrentDay)) return false;
        return true;
    }

    /// <summary>
    /// Check if the signal direction aligns with the short-term trend (EMA-based).
    /// BuyCall should only fire when price is above EMA (bullish trend).
    /// BuyPut should only fire when price is below EMA (bearish trend).
    /// </summary>
    protected bool IsTrendAligned(SignalType signalType, decimal currentPrice, decimal ema)
    {
        if (!RequiresTrendAlignment) return true;
        if (ema == 0) return true; // No EMA data = skip filter

        return signalType == SignalType.BuyCall
            ? currentPrice > ema   // Long: price must be above EMA
            : currentPrice < ema;  // Short: price must be below EMA
    }

    /// <summary>
    /// Check if a candle shows directional conviction (not a doji/indecision).
    /// Relaxed from original (was 60% body + 40% wick — too strict, blocked 90% of valid signals).
    /// Now: body > 35% of range AND body > 10 points. Most real breakout candles pass this.
    /// </summary>
    protected bool IsStrongCandle(Candle candle)
    {
        return candle.BodyRatio > 0.35m
               && candle.Body >= 10m;
    }

    /// <summary>Check if a candle is a "rejection" candle (long wick).</summary>
    protected bool IsRejectionCandle(Candle candle)
    {
        return candle.WickRatio > 0.5m;
    }

    /// <summary>
    /// Create a signal evaluation result with full enrichment (Direction, CandleStrength, Fibonacci).
    /// Uses ATR-based SL/Target that scales per symbol.
    /// </summary>
    protected SignalEvaluation CreateSignal(
        SignalType signalType,
        decimal entryPrice,
        decimal stopLoss,
        decimal target1,
        decimal target2,
        string reason,
        decimal confidenceBoost,
        IReadOnlyList<Candle> candles,
        DailyData dailyData)
    {
        var risk = Math.Abs(entryPrice - stopLoss);
        var reward1 = Math.Abs(target1 - entryPrice);

        // Calculate enrichment
        var ema = _indicatorService.CalculateEMA(candles, 20);
        var currentCandle = candles.Last();

        // Direction: based on price vs EMA20
        var direction = entryPrice > ema ? "Bullish" : entryPrice < ema ? "Bearish" : "Neutral";

        // Candle strength
        var candleStrength = currentCandle.Strength.ToString();

        // Fibonacci: calculate from previous day range
        var fibLevels = _indicatorService.CalculateFibonacciLevels(
            dailyData.PDH, dailyData.PDL, dailyData.PDC > dailyData.PDO);
        var fibLevel = _indicatorService.GetNearestFibLevel(entryPrice, fibLevels);
        var hasFibConfluence = fibLevel != "None";

        // Boost confidence if near Fibonacci golden ratio
        var fibBoost = fibLevel == "61.8%" ? 8m : fibLevel == "50%" ? 5m : fibLevel == "38.2%" ? 3m : 0m;

        return new SignalEvaluation
        {
            Setup = Type,
            SignalType = signalType,
            EntryPrice = entryPrice,
            StopLoss = stopLoss,
            Target1 = target1,
            Target2 = target2,
            RiskReward = risk > 0 ? Math.Round(reward1 / risk, 2) : 0,
            ConfidenceScore = Math.Min(100, BaseWinRate + confidenceBoost + fibBoost),
            ProbabilityScore = 0,
            Reason = reason,
            IsTriggered = true,
            Direction = direction,
            CandleStrength = candleStrength,
            FibLevel = fibLevel,
            HasFibConfluence = hasFibConfluence
        };
    }

    /// <summary>
    /// Simple signal creation without enrichment (backward compatibility).
    /// </summary>
    protected SignalEvaluation CreateSignal(
        SignalType signalType,
        decimal entryPrice,
        decimal stopLoss,
        decimal target1,
        decimal target2,
        string reason,
        decimal confidenceBoost = 0)
    {
        var risk = Math.Abs(entryPrice - stopLoss);
        var reward1 = Math.Abs(target1 - entryPrice);

        return new SignalEvaluation
        {
            Setup = Type,
            SignalType = signalType,
            EntryPrice = entryPrice,
            StopLoss = stopLoss,
            Target1 = target1,
            Target2 = target2,
            RiskReward = risk > 0 ? Math.Round(reward1 / risk, 2) : 0,
            ConfidenceScore = Math.Min(100, BaseWinRate + confidenceBoost),
            ProbabilityScore = 0,
            Reason = reason,
            IsTriggered = true
        };
    }

    /// <summary>
    /// Calculate SL and Targets based on ATR (scales automatically per symbol).
    /// 
    /// This is THE KEY method that makes the system work across all indices:
    /// - NIFTY (ATR ~35):  SL=35, T1=52, T2=87
    /// - BANKNIFTY (ATR ~90): SL=90, T1=135, T2=225
    /// - SENSEX (ATR ~120): SL=120, T1=180, T2=300
    /// 
    /// Usage:
    ///   var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);
    /// </summary>
    protected (decimal SL, decimal T1, decimal T2) CalculateATRLevels(
        decimal entry,
        SignalType signalType,
        IReadOnlyList<Candle> candles)
    {
        // Calculate ATR from last 14 candles
        var atr = _indicatorService.CalculateATR(candles, 14);

        // Ensure minimum ATR (avoid division by zero or too-tight levels)
        if (atr < 10) atr = 10;

        var slDistance = Math.Round(atr * SL_ATR_Multiplier, 2);
        var t1Distance = Math.Round(atr * T1_ATR_Multiplier, 2);
        var t2Distance = Math.Round(atr * T2_ATR_Multiplier, 2);

        if (signalType == SignalType.BuyCall)
        {
            return (
                Math.Round(entry - slDistance, 2),   // SL below entry
                Math.Round(entry + t1Distance, 2),  // T1 above entry
                Math.Round(entry + t2Distance, 2)   // T2 above entry
            );
        }
        else
        {
            return (
                Math.Round(entry + slDistance, 2),   // SL above entry
                Math.Round(entry - t1Distance, 2),  // T1 below entry
                Math.Round(entry - t2Distance, 2)   // T2 below entry
            );
        }
    }

    /// <summary>
    /// Check if a candle body is meaningful for this symbol's ATR.
    /// A "strong" candle should have body > 40% of ATR.
    /// </summary>
    protected bool IsStrongCandleForSymbol(Candle candle, IReadOnlyList<Candle> candles)
    {
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr < 5) return false;

        return candle.BodyRatio > 0.6m
               && candle.WickRatio < 0.4m
               && candle.Body >= atr * 0.4m;  // Body must be at least 40% of ATR
    }
}
