using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningScalps;

/// <summary>
/// Setup 2: Gap Fill Scalp
/// Time: 9:30 AM - 10:00 AM
/// Frequency: ~72% of days
/// Win Rate: 70%
/// </summary>
public class Setup2_GapFillScalp : SetupBase
{
    public override SetupType Type => SetupType.Setup2_GapFillScalp;
    public override int Priority => 2;
    public override decimal BaseWinRate => 70m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy, MarketRegime.HighVolatility };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(10, 0, 0));

    public Setup2_GapFillScalp(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup2_GapFillScalp> logger)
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
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        var firstCandle = candles.First();
        var currentCandle = candles.Last();

        // Check if there is a gap
        var gap = currentCandle.Open - dailyData.PDC;
        var gapPercent = Math.Abs(gap) / dailyData.PDC;

        // Gap must be significant but not extreme
        if (Math.Abs(gap) < 15) return Task.FromResult<SignalEvaluation?>(null);
        if (gapPercent > 0.015m) return Task.FromResult<SignalEvaluation?>(null); // > 1.5% gap

        // ===== GAP DOWN FILL: Buy Call =====
        if (gap < 0 && currentCandle.IsBullish && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry - 30, 2);
            var t1 = Math.Round(entry + 60, 2);
            var t2 = Math.Round(entry + 70, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Gap Fill Scalp: Gap down of {Math.Abs(gap):F2} pts. Targeting PDC at {dailyData.PDC}",
                5m));
        }

        // ===== GAP UP FILL: Buy Put =====
        if (gap > 0 && currentCandle.IsBearish && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry + 30, 2);
            var t1 = Math.Round(entry - 60, 2);
            var t2 = Math.Round(entry - 70, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Gap Fill Scalp: Gap up of {Math.Abs(gap):F2} pts. Targeting PDC at {dailyData.PDC}",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}