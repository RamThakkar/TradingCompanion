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
/// 
/// Improvements:
/// - CRITICAL FIX: Gap must be > 0.5% of previous close (was firing on tiny 18pt gaps)
/// - First candle must recover > 50% of gap (stronger confirmation)
/// - PassesPreChecks for time/day/ADX filters
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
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
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var firstCandle = candles.First();
        var currentCandle = candles.Last();

        // Check if there is a gap
        var gap = currentCandle.Open - dailyData.PDC;
        var gapPercent = Math.Abs(gap) / dailyData.PDC;

        // CRITICAL FIX: Gap must be > 0.5% of previous close (not just 15pts)
        if (gapPercent < 0.005m) return Task.FromResult<SignalEvaluation?>(null);
        if (gapPercent > 0.015m) return Task.FromResult<SignalEvaluation?>(null); // > 1.5% gap too extreme

        // First candle must recover > 50% of gap (stronger confirmation)
        var gapRecovery = Math.Abs(firstCandle.Close - firstCandle.Open) / Math.Abs(gap);
        if (gapRecovery < 0.5m) return Task.FromResult<SignalEvaluation?>(null);

        // ===== GAP DOWN FILL: Buy Call =====
        if (gap < 0 && firstCandle.IsBullish && currentCandle.IsBullish && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry - StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Gap Fill Scalp: Gap down of {Math.Abs(gap):F2} pts ({gapPercent:P1}). Recovery: {gapRecovery:P0}. Targeting PDC at {dailyData.PDC}",
                5m));
        }

        // ===== GAP UP FILL: Buy Put =====
        if (gap > 0 && firstCandle.IsBearish && currentCandle.IsBearish && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry + StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Gap Fill Scalp: Gap up of {Math.Abs(gap):F2} pts ({gapPercent:P1}). Recovery: {gapRecovery:P0}. Targeting PDC at {dailyData.PDC}",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
