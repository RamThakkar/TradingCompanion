using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningTrend;

/// <summary>
/// Setup 5: 20 EMA Pullback
/// Time: Morning (Trending Days)
/// Frequency: ~65% of days
/// Win Rate: 70%
/// </summary>
public class Setup5_20EMAPullback : SetupBase
{
    public override SetupType Type => SetupType.Setup5_20EMAPullback;
    public override int Priority => 5;
    public override decimal BaseWinRate => 70m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Tuesday };

    public Setup5_20EMAPullback(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup5_20EMAPullback> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (candles.Count < 20) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsRegimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH SETUP: Uptrend, pullback to EMA =====
        if (context.Regime == MarketRegime.TrendingBullish)
        {
            // Price must touch or come close to EMA
            if (currentCandle.Low > ema + 5) return Task.FromResult<SignalEvaluation?>(null);

            // Must form a bullish pinbar
            if (!currentCandle.IsBullish || !IsStrongCandle(currentCandle))
                return Task.FromResult<SignalEvaluation?>(null);

            if (currentCandle.LowerWick < currentCandle.Body * 2)
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(currentCandle.Low - 15, 2);
            var t1 = Math.Round(entry + 35, 2);
            var t2 = Math.Round(entry + 55, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"20 EMA Pullback: Price touched EMA at {ema:F2} with bullish pinbar",
                5m));
        }

        // ===== BEARISH SETUP: Downtrend, bounce to EMA =====
        if (context.Regime == MarketRegime.TrendingBearish)
        {
            if (currentCandle.High < ema - 5) return Task.FromResult<SignalEvaluation?>(null);

            if (!currentCandle.IsBearish || !IsStrongCandle(currentCandle))
                return Task.FromResult<SignalEvaluation?>(null);

            if (currentCandle.UpperWick < currentCandle.Body * 2)
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(currentCandle.High + 15, 2);
            var t1 = Math.Round(entry - 35, 2);
            var t2 = Math.Round(entry - 55, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"20 EMA Pullback: Price touched EMA at {ema:F2} with bearish pinbar",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}