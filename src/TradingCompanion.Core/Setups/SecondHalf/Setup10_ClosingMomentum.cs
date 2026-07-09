using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.SecondHalf;

/// <summary>
/// Setup 10: Closing Hour Momentum
/// Time: 2:30 PM
/// Frequency: ~65% of days
/// Win Rate: 60%
/// 
/// CRITICAL FIX (fires too often, 96 trades/year):
/// - PassesPreChecks for time/day/ADX filters
/// - ADX > 25 required (must have strong trend into close)
/// - IsTrendAligned check using 20 EMA
/// - Current candle body must be > 25pts (not just any "strong" candle)
/// - Previous candle must also be in same direction (2 consecutive candles = momentum)
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup10_ClosingMomentum : SetupBase
{
    public override SetupType Type => SetupType.Setup10_ClosingMomentum;
    public override int Priority => 10;
    public override decimal BaseWinRate => 60m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish, MarketRegime.Choppy };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(14, 30, 0), new TimeSpan(14, 35, 0));

    public Setup10_ClosingMomentum(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup10_ClosingMomentum> logger)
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

        // ADX > 25 required (must have strong trend into close)
        if (context.ADX < 25) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles.ElementAtOrDefault(candles.Count - 2);

        if (prevCandle == null) return Task.FromResult<SignalEvaluation?>(null);

        // Current candle body must be > 25pts (not just any "strong" candle)
        if (currentCandle.Body < 25) return Task.FromResult<SignalEvaluation?>(null);

        // Must not have a long wick (rejection)
        if (IsRejectionCandle(currentCandle)) return Task.FromResult<SignalEvaluation?>(null);

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH MOMENTUM =====
        if (currentCandle.IsBullish && IsStrongCandle(currentCandle))
        {
            // Previous candle must also be bullish (2 consecutive = momentum)
            if (!prevCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);

            // Trend alignment check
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
                $"Closing Hour Momentum: 2 consecutive bullish candles. Body: {currentCandle.Body:F0}pts. ADX: {context.ADX:F1}",
                0m));
        }

        // ===== BEARISH MOMENTUM =====
        if (currentCandle.IsBearish && IsStrongCandle(currentCandle))
        {
            // Previous candle must also be bearish (2 consecutive = momentum)
            if (!prevCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);

            // Trend alignment check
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
                $"Closing Hour Momentum: 2 consecutive bearish candles. Body: {currentCandle.Body:F0}pts. ADX: {context.ADX:F1}",
                0m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
