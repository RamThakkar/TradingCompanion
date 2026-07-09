using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.SecondHalf;

/// <summary>
/// Setup 8: Lunch Break Range Breakout
/// Time: 1:15 PM - 2:00 PM
/// Frequency: ~70% of days
/// Win Rate: 62%
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - Range during lunch must be less than ATR (tight consolidation)
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup8_LunchBreakRange : SetupBase
{
    public override SetupType Type => SetupType.Setup8_LunchBreakRange;
    public override int Priority => 8;
    public override decimal BaseWinRate => 62m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(13, 15, 0), new TimeSpan(14, 0, 0));

    public Setup8_LunchBreakRange(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup8_LunchBreakRange> logger)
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

        if (candles.Count < 5) return Task.FromResult<SignalEvaluation?>(null);

        // Get lunch range (12:15 PM - 1:00 PM)
        var lunchCandles = candles.Where(c =>
            c.Timestamp.TimeOfDay >= new TimeSpan(12, 15, 0) &&
            c.Timestamp.TimeOfDay <= new TimeSpan(13, 0, 0)).ToList();

        if (lunchCandles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var rangeHigh = lunchCandles.Max(c => c.High);
        var rangeLow = lunchCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Range during lunch must be < ATR (tight consolidation)
        if (range > context.ATR) return Task.FromResult<SignalEvaluation?>(null);

        // Also filter out extremely tight ranges (no meaningful setup)
        if (range < 10) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // ===== BULLISH BREAKOUT =====
        if (currentCandle.Close > rangeHigh && IsStrongCandle(currentCandle))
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
                $"Lunch Break Range Breakout: Price broke above range high at {rangeHigh:F2}. Range: {range:F0}pts (ATR: {context.ATR:F0})",
                5m));
        }

        // ===== BEARISH BREAKOUT =====
        if (currentCandle.Close < rangeLow && IsStrongCandle(currentCandle))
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
                $"Lunch Break Range Breakout: Price broke below range low at {rangeLow:F2}. Range: {range:F0}pts (ATR: {context.ATR:F0})",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
