using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningTrend;

/// <summary>
/// Setup 4: 10:00 AM Breakout
/// Time: 10:15 AM - 11:00 AM
/// Frequency: ~65% of days
/// Win Rate: 58%
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - IsTrendAligned check using 20 EMA
/// - Range (10AM high - 10AM low) must be > 25pts
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup4_10AMBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup4_10AMBreakout;
    public override int Priority => 4;
    public override decimal BaseWinRate => 58m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Monday, DayOfWeek.Tuesday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(10, 15, 0), new TimeSpan(11, 0, 0));

    public Setup4_10AMBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup4_10AMBreakout> logger)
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

        if (candles.Count < 4) return Task.FromResult<SignalEvaluation?>(null);

        // Get the 9:15 - 10:00 AM range candles
        var rangeCandles = candles.Where(c =>
            c.Timestamp.TimeOfDay >= new TimeSpan(9, 15, 0) &&
            c.Timestamp.TimeOfDay <= new TimeSpan(10, 0, 0)).ToList();

        if (rangeCandles.Count < 3) return Task.FromResult<SignalEvaluation?>(null);

        var rangeHigh = rangeCandles.Max(c => c.High);
        var rangeLow = rangeCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Range must be > 25pts (meaningful consolidation)
        if (range < 25) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles.ElementAtOrDefault(candles.Count - 2);

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH BREAKOUT =====
        if (currentCandle.Close > rangeHigh &&
            IsStrongCandle(currentCandle) &&
            (prevCandle == null || prevCandle.Close <= rangeHigh))
        {
            if (!IsTrendAligned(SignalType.BuyCall, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry - StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"10:00 AM Breakout: Price broke above range high at {rangeHigh:F2}. Range: {range:F0}pts",
                5m));
        }

        // ===== BEARISH BREAKOUT =====
        if (currentCandle.Close < rangeLow &&
            IsStrongCandle(currentCandle) &&
            (prevCandle == null || prevCandle.Close >= rangeLow))
        {
            if (!IsTrendAligned(SignalType.BuyPut, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(entry + StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"10:00 AM Breakout: Price broke below range low at {rangeLow:F2}. Range: {range:F0}pts",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
