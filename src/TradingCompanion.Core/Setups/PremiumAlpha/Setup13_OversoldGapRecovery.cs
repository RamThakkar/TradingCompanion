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
        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsTimeMatch()) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsRegimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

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
        if (gapPercent > 0.03m) return Task.FromResult<SignalEvaluation?>(null); // > 3% gap

        // First 15-min candle must be GREEN
        if (!firstCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);

        // Must cover more than 50% of the gap
        var gapRecovered = (firstCandle.Close - firstCandle.Open) / Math.Abs(gap);
        if (gapRecovered < 0.5m) return Task.FromResult<SignalEvaluation?>(null);

        var entry = Math.Round(firstCandle.Close, 2);
        var sl = Math.Round(firstCandle.Low - 15, 2);
        var t1 = Math.Round(dailyData.PDC, 2);
        var t2 = Math.Round(dailyData.EMA20, 2);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyCall,
            entry,
            sl,
            t1,
            t2,
            $"Oversold Gap Recovery: Gap down {Math.Abs(gap):F2} pts recovered by {gapRecovered:P0}",
            15m));
    }
}