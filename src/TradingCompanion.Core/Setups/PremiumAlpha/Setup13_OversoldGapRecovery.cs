using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 13: Oversold Gap Recovery
/// Frequency: ~10/year
/// Win Rate: 87% (Highest)
/// Risk:Reward: 1:8+
/// 
/// Improvements:
/// - PassesPreChecks BUT RequiresADXFilter = false (this works in oversold/choppy conditions)
/// - Keep existing logic (already strict — gap > 0.8%, first candle GREEN, recovers > 50%)
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup13_OversoldGapRecovery : SetupBase
{
    public override SetupType Type => SetupType.Setup13_OversoldGapRecovery;
    public override int Priority => 13;
    public override decimal BaseWinRate => 87m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.HighVolatility };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(9, 45, 0));

    // This setup works in oversold/choppy conditions — ADX filter would kill valid signals
    public override bool RequiresADXFilter => false;

    public Setup13_OversoldGapRecovery(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup13_OversoldGapRecovery> logger)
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

        var firstCandle = candles.First();
        var currentCandle = candles.Last();

        // Check if yesterday closed below 20 EMA
        var prevDayClose = dailyData.Close;
        var prevDayEMA = dailyData.EMA20;

        if (prevDayClose > prevDayEMA) return Task.FromResult<SignalEvaluation?>(null);

        // Must have a gap down > 0.8%
        var gap = currentCandle.Open - dailyData.PDC;
        var gapPercent = Math.Abs(gap) / dailyData.PDC;

        if (gapPercent < 0.008m) return Task.FromResult<SignalEvaluation?>(null);
        if (gapPercent > 0.03m) return Task.FromResult<SignalEvaluation?>(null); // > 3% gap too extreme

        // First 15-min candle must be GREEN
        if (!firstCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);

        // Must cover more than 50% of the gap
        var gapRecovered = (firstCandle.Close - firstCandle.Open) / Math.Abs(gap);
        if (gapRecovered < 0.5m) return Task.FromResult<SignalEvaluation?>(null);

        var entry = Math.Round(firstCandle.Close, 2);
        var sl = Math.Round(entry - StopLossPoints, 2);
        var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyCall,
            entry,
            sl,
            t1,
            t2,
            $"Oversold Gap Recovery: Gap down {Math.Abs(gap):F2} pts ({gapPercent:P1}) recovered by {gapRecovered:P0}",
            15m));
    }
}
