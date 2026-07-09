using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.SecondHalf;

/// <summary>
/// Setup 9: 2:00 PM Reversal
/// Time: 2:00 PM
/// Frequency: ~55% of days
/// Win Rate: 68%
/// </summary>
public class Setup9_2PMReversal : SetupBase
{
    public override SetupType Type => SetupType.Setup9_2PMReversal;
    public override int Priority => 9;
    public override decimal BaseWinRate => 68m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(14, 0, 0), new TimeSpan(14, 15, 0));

    public Setup9_2PMReversal(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup9_2PMReversal> logger)
        : base(indicatorService, logger)
    {
    }

    // ✅ FIXED: Removed 'async' and added 'Task.FromResult'
    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (candles.Count < 1) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsTimeMatch()) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsRegimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // Calculate 20 EMA for 15-min candles
        var ema = _indicatorService.CalculateEMA(candles, 20);
        var distance = currentCandle.Close - ema;
        var absDistance = Math.Abs(distance);

        // Must be stretched 50+ points from EMA
        if (absDistance < 50) return Task.FromResult<SignalEvaluation?>(null);

        // ===== LONG SETUP: Price is below EMA =====
        if (distance < 0)
        {
            // Wait for bullish reversal candle
            if (currentCandle.IsBullish && IsStrongCandle(currentCandle))
            {
                var entry = Math.Round(currentCandle.Close, 2);
                var sl = Math.Round(entry - 15, 2);
                var t1 = Math.Round(ema, 2);
                var t2 = Math.Round(entry + 45, 2);

                return Task.FromResult<SignalEvaluation?>(CreateSignal(
                    SignalType.BuyCall,
                    entry,
                    sl,
                    t1,
                    t2,
                    $"2:00 PM Reversal: Price is {absDistance:F2} pts below 20 EMA. Targeting mean reversion.",
                    5m));
            }
        }

        // ===== SHORT SETUP: Price is above EMA =====
        if (distance > 0)
        {
            if (currentCandle.IsBearish && IsStrongCandle(currentCandle))
            {
                var entry = Math.Round(currentCandle.Close, 2);
                var sl = Math.Round(entry + 15, 2);
                var t1 = Math.Round(ema, 2);
                var t2 = Math.Round(entry - 45, 2);

                return Task.FromResult<SignalEvaluation?>(CreateSignal(
                    SignalType.BuyPut,
                    entry,
                    sl,
                    t1,
                    t2,
                    $"2:00 PM Reversal: Price is {absDistance:F2} pts above 20 EMA. Targeting mean reversion.",
                    5m));
            }
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}