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
/// </summary>
public class Setup10_ClosingMomentum : SetupBase
{
    public override SetupType Type => SetupType.Setup10_ClosingMomentum;
    public override int Priority => 10;
    public override decimal BaseWinRate => 60m;

    // ✅ ADDED: Best Regimes (Works in most regimes except Crisis)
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
        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsTimeMatch()) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // Candle body must be > 15 points
        if (currentCandle.Body < 15) return Task.FromResult<SignalEvaluation?>(null);

        // Must not have a long wick (rejection)
        if (IsRejectionCandle(currentCandle)) return Task.FromResult<SignalEvaluation?>(null);

        // ===== BULLISH MOMENTUM =====
        if (currentCandle.IsBullish && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(currentCandle.Low - 10, 2);
            var t1 = Math.Round(entry + 15, 2);
            var t2 = Math.Round(entry + 30, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Closing Hour Momentum: Strong bullish candle at {entry:F2}",
                0m));
        }

        // ===== BEARISH MOMENTUM =====
        if (currentCandle.IsBearish && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var sl = Math.Round(currentCandle.High + 10, 2);
            var t1 = Math.Round(entry - 15, 2);
            var t2 = Math.Round(entry - 30, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Closing Hour Momentum: Strong bearish candle at {entry:F2}",
                0m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}