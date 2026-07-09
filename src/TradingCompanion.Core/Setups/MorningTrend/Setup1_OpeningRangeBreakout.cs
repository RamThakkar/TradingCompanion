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
/// 
/// Improvements:
/// - Opening range must be > 30pts (filter out noise/tiny ranges)
/// - PassesPreChecks for time/day/ADX filters
/// - IsTrendAligned check using 20 EMA
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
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
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        // Need at least 2 candles (9:15 and 9:30)
        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var firstCandle = candles.First();
        var currentCandle = candles.Last();

        // Opening range = first 15-min candle (9:15 - 9:30)
        var openingHigh = firstCandle.High;
        var openingLow = firstCandle.Low;

        // Opening range must be > 30pts (filter out noise/tiny ranges)
        var openingRange = openingHigh - openingLow;
        if (openingRange < 30) return Task.FromResult<SignalEvaluation?>(null);

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH SETUP: Break above opening high =====
        if (currentCandle.Close > openingHigh && IsStrongCandle(currentCandle))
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
                $"Opening Range Breakout: Price broke above opening high at {openingHigh}. Range: {openingRange:F0}pts",
                5m));
        }

        // ===== BEARISH SETUP: Break below opening low =====
        if (currentCandle.Close < openingLow && IsStrongCandle(currentCandle))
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
                $"Opening Range Breakout: Price broke below opening low at {openingLow}. Range: {openingRange:F0}pts",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
