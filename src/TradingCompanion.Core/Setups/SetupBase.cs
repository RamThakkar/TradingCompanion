using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups;

/// <summary>
/// Base class for all trading setups
/// </summary>
public abstract class SetupBase
{
    protected readonly ILogger _logger;
    protected readonly ITechnicalIndicatorService _indicatorService;

    protected SetupBase(ITechnicalIndicatorService indicatorService, ILogger logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Unique identifier for this setup
    /// </summary>
    public abstract SetupType Type { get; }

    /// <summary>
    /// Priority order (lower number = higher priority)
    /// </summary>
    public abstract int Priority { get; }

    /// <summary>
    /// Base win rate from historical data
    /// </summary>
    public abstract decimal BaseWinRate { get; }

    /// <summary>
    /// Best market regimes for this setup
    /// </summary>
    public abstract List<MarketRegime> BestRegimes { get; }

    /// <summary>
    /// Best days of the week for this setup
    /// </summary>
    public virtual List<DayOfWeek> BestDays => new() { DayOfWeek.Wednesday, DayOfWeek.Thursday };

    /// <summary>
    /// Days to avoid
    /// </summary>
    public virtual List<DayOfWeek> AvoidDays => new() { DayOfWeek.Monday, DayOfWeek.Friday };

    /// <summary>
    /// Time window when this setup is most effective
    /// </summary>
    public virtual (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(15, 15, 0));

    /// <summary>
    /// Evaluate if this setup is triggered
    /// </summary>
    public abstract Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context);

    /// <summary>
    /// Check if current market conditions match this setup's best regime
    /// </summary>
    protected bool IsRegimeMatch(MarketContext context)
    {
        return BestRegimes.Contains(context.Regime);
    }

    /// <summary>
    /// Check if current day is suitable for this setup
    /// </summary>
    protected bool IsDayMatch(MarketContext context)
    {
        if (AvoidDays.Contains(context.CurrentDay)) return false;
        if (BestDays.Any() && !BestDays.Contains(context.CurrentDay)) return false;
        return true;
    }

    /// <summary>
    /// Check if current time is within the setup's time window.
    /// Uses MarketContext.CurrentTime (works correctly in both live and backtest).
    /// </summary>
    protected bool IsTimeMatch(MarketContext context)
    {
        var time = context.CurrentTime;
        var (start, end) = TimeWindow;
        return time >= start && time <= end;
    }

    /// <summary>
    /// Check if a candle is "strong" (body > 60% of range)
    /// </summary>
    protected bool IsStrongCandle(Candle candle)
    {
        return candle.BodyRatio > 0.6m && candle.WickRatio < 0.4m;
    }

    /// <summary>
    /// Check if a candle is a "rejection" candle (long wick)
    /// </summary>
    protected bool IsRejectionCandle(Candle candle)
    {
        return candle.WickRatio > 0.5m;
    }

    /// <summary>
    /// Create a signal evaluation result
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
        var reward2 = Math.Abs(target2 - entryPrice);

        return new SignalEvaluation
        {
            Setup = Type,
            SignalType = signalType,
            EntryPrice = entryPrice,
            StopLoss = stopLoss,
            Target1 = target1,
            Target2 = target2,
            RiskReward = Math.Round(reward1 / risk, 2),
            ConfidenceScore = Math.Min(100, BaseWinRate + confidenceBoost),
            ProbabilityScore = 0, // Will be calculated by ProbabilityEngine
            Reason = reason,
            IsTriggered = true
        };
    }

    /// <summary>
    /// Calculate stop-loss based on ATR
    /// </summary>
    protected decimal CalculateATRStopLoss(decimal price, Candle latest, int multiplier = 1)
    {
        var atr = latest.Range;
        return Math.Round(price - (atr * multiplier), 2);
    }

    /// <summary>
    /// Calculate targets with a minimum floor.
    /// Target = MAX(calculated value, minimum floor)
    /// 
    /// This way:
    /// - On volatile days: targets are bigger (calculated wins)
    /// - On quiet days: targets hit the floor (minimum guaranteed R:R)
    /// 
    /// Usage:
    ///   var (t1, t2) = CalculateTargets(entry, sl, minT1: 30, minT2: 60);  // Scalp
    ///   var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);  // Trend
    /// </summary>
    protected (decimal T1, decimal T2) CalculateTargets(
        decimal entry,
        decimal sl,
        decimal minT1,
        decimal minT2,
        decimal riskMultiplierT1 = 1.5m,
        decimal riskMultiplierT2 = 2.5m)
    {
        var risk = Math.Abs(entry - sl);
        var direction = entry > sl ? 1 : -1; // 1 for Long, -1 for Short

        var calculatedT1 = risk * riskMultiplierT1;
        var calculatedT2 = risk * riskMultiplierT2;

        // Apply minimum floor: use whichever is BIGGER
        var t1Distance = Math.Max(calculatedT1, minT1);
        var t2Distance = Math.Max(calculatedT2, minT2);

        return (
            Math.Round(entry + (t1Distance * direction), 2),
            Math.Round(entry + (t2Distance * direction), 2)
        );
    }
}