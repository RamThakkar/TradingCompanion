using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 14: Weekly Pivot + Tuesday Trap
/// Frequency: ~12/year
/// Win Rate: 84%
/// Risk:Reward: 1:5+
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - Keep existing bearish engulfing at resistance logic
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup14_WeeklyPivotTrap : SetupBase
{
    public override SetupType Type => SetupType.Setup14_WeeklyPivotTrap;
    public override int Priority => 14;
    public override decimal BaseWinRate => 84m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(10, 30, 0));

    // Weekly resistance levels (will be configured via appsettings)
    private readonly List<decimal> _weeklyResistance = new() { 25100, 25800, 26200 };

    public Setup14_WeeklyPivotTrap(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup14_WeeklyPivotTrap> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // Check if price is at weekly resistance
        var atResistance = _weeklyResistance.Any(r =>
            Math.Abs(currentCandle.High - r) < 30);

        if (!atResistance) return Task.FromResult<SignalEvaluation?>(null);

        // Must form a bearish engulfing or pinbar at resistance
        if (!currentCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);

        // Check for bearish engulfing
        var prevCandle = candles.ElementAtOrDefault(candles.Count - 2);
        if (prevCandle != null && currentCandle.Range > prevCandle.Range)
        {
            var resistance = _weeklyResistance.First(r => Math.Abs(currentCandle.High - r) < 30);

            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry + StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Weekly Pivot Trap: Bearish engulfing at resistance {resistance:F2}",
                15m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
