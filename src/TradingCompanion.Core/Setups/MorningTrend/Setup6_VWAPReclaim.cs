using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningTrend;

/// <summary>
/// Setup 6: VWAP Reclaim
/// Time: 9:30 AM - 10:00 AM
/// Frequency: ~30% of days
/// Win Rate: 78% (Highest)
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - Keep existing gap down + PDO reclaim logic (already good)
/// - Break candle body must be > 20pts
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup6_VWAPReclaim : SetupBase
{
    public override SetupType Type => SetupType.Setup6_VWAPReclaim;
    public override int Priority => 6;
    public override decimal BaseWinRate => 78m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Tuesday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(10, 0, 0));

    public Setup6_VWAPReclaim(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup6_VWAPReclaim> logger)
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

        if (candles.Count < 3) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // Must have a gap down
        var gap = currentCandle.Open - dailyData.PDO;
        if (gap >= 0) return Task.FromResult<SignalEvaluation?>(null);

        var gapPercent = Math.Abs(gap) / dailyData.PDO;
        if (gapPercent < 0.003m) return Task.FromResult<SignalEvaluation?>(null); // < 0.3% gap
        if (gapPercent > 0.015m) return Task.FromResult<SignalEvaluation?>(null); // > 1.5% gap

        // Must reclaim PDO within first 45 minutes
        if (currentCandle.Timestamp.TimeOfDay > new TimeSpan(10, 0, 0)) return Task.FromResult<SignalEvaluation?>(null);

        // Find the candle that broke above PDO
        var breakCandle = candles.FirstOrDefault(c =>
            c.Close > dailyData.PDO &&
            c.Timestamp.TimeOfDay <= new TimeSpan(10, 0, 0));

        if (breakCandle == null) return Task.FromResult<SignalEvaluation?>(null);

        // Break candle must be strong and bullish
        if (!breakCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);
        if (breakCandle.Body < 20) return Task.FromResult<SignalEvaluation?>(null); // Body must be > 20pts
        if (IsRejectionCandle(breakCandle)) return Task.FromResult<SignalEvaluation?>(null);

        var entry = Math.Round(breakCandle.Close, 2);
        var sl = Math.Round(entry - StopLossPoints, 2);
        var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyCall,
            entry,
            sl,
            t1,
            t2,
            $"VWAP Reclaim: Price gapped down to {currentCandle.Open:F2}, reclaimed PDO at {dailyData.PDO:F2} with strong candle (body: {breakCandle.Body:F0}pts).",
            10m));
    }
}
