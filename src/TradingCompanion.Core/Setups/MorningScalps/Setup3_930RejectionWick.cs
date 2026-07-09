using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningScalps;

/// <summary>
/// Setup 3: 9:30 Rejection Wick
/// Time: 9:30 AM - 9:45 AM
/// Frequency: ~65% of days
/// Win Rate: 68%
/// </summary>
public class Setup3_930RejectionWick : SetupBase
{
    public override SetupType Type => SetupType.Setup3_930RejectionWick;
    public override int Priority => 3;
    public override decimal BaseWinRate => 68m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(9, 45, 0));

    public Setup3_930RejectionWick(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup3_930RejectionWick> logger)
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
        if (!IsRegimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        var firstCandle = candles.First(); // 9:15 AM
        var secondCandle = candles.ElementAtOrDefault(1); // 9:30 AM

        if (secondCandle == null) return Task.FromResult<SignalEvaluation?>(null);

        // ===== SHORT SETUP: 9:15 spiked up, 9:30 reversed down =====
        if (firstCandle.High > firstCandle.Open + 10 &&
            secondCandle.IsBearish &&
            secondCandle.Close < firstCandle.Open &&
            secondCandle.UpperWick > secondCandle.Body * 2)
        {
            var entry = Math.Round(secondCandle.Close, 2);
            var sl = Math.Round(entry + 30, 2);
            var t1 = Math.Round(entry - 60, 2);
            var t2 = Math.Round(entry - 70, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"9:30 Rejection Wick: Price spiked to {firstCandle.High:F2}, rejected at {secondCandle.Close:F2}",
                5m));
        }

        // ===== LONG SETUP: 9:15 spiked down, 9:30 reversed up =====
        if (firstCandle.Low < firstCandle.Open - 10 &&
            secondCandle.IsBullish &&
            secondCandle.Close > firstCandle.Open &&
            secondCandle.LowerWick > secondCandle.Body * 2)
        {
            var entry = Math.Round(secondCandle.Close, 2);
            var sl = Math.Round(entry - 30, 2);
            var t1 = Math.Round(entry + 60, 2);
            var t2 = Math.Round(entry + 70, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"9:30 Rejection Wick: Price spiked to {firstCandle.Low:F2}, rejected at {secondCandle.Close:F2}",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}