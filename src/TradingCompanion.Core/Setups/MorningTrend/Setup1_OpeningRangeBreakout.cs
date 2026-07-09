using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningScalps;

/// <summary>
/// Setup 1: Opening Range Breakout
/// Time: 9:30 AM - 9:45 AM
/// Frequency: ~95% of days
/// Win Rate: 65%
/// </summary>
public class Setup1_OpeningRangeBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup1_OpeningRangeBreakout;
    public override int Priority => 1;
    public override decimal BaseWinRate => 65m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy, MarketRegime.HighVolatility };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(9, 45, 0));

    public Setup1_OpeningRangeBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup1_OpeningRangeBreakout> logger)
        : base(indicatorService, logger)
    {
    }


    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        // Need at least 2 candles (9:15 and 9:30)
        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        // Check time window
        if (!IsTimeMatch()) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsRegimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        var firstCandle = candles.First();
        var currentCandle = candles.Last();

        // Opening range = first 15-min candle (9:15 - 9:30)
        var openingHigh = firstCandle.High;
        var openingLow = firstCandle.Low;

        // Opening range must have sufficient range
        var openingRange = openingHigh - openingLow;
        if (openingRange < 15) return Task.FromResult<SignalEvaluation?>(null);

        // ===== BULLISH SETUP: Break above opening high =====
        if (currentCandle.Close > openingHigh && IsStrongCandle(currentCandle))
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
                $"Opening Range Breakout: Price broke above opening high at {openingHigh}",
                5m));
        }

        // ===== BEARISH SETUP: Break below opening low =====
        if (currentCandle.Close < openingLow && IsStrongCandle(currentCandle))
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
                $"Opening Range Breakout: Price broke below opening low at {openingLow}",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}