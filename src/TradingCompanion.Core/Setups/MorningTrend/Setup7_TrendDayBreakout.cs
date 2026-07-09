using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningTrend;

/// <summary>
/// Setup 7: Trend Day Breakout (HHHL/LHLL)
/// Time: Morning
/// Frequency: ~35/year
/// Win Rate: 72%
/// </summary>
public class Setup7_TrendDayBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup7_TrendDayBreakout;
    public override int Priority => 7;
    public override decimal BaseWinRate => 72m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Wednesday, DayOfWeek.Thursday };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Friday };

    public Setup7_TrendDayBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup7_TrendDayBreakout> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (candles.Count < 5) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsRegimeMatch(context)) return Task.FromResult<SignalEvaluation?>(null);
        if (!IsDayMatch(context)) return Task.FromResult<SignalEvaluation?>(null);

        // Get first 4 candles (9:15, 9:30, 9:45, 10:00)
        var first4 = candles.Take(4).ToList();
        if (first4.Count < 4) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // ===== CHECK HHHL (Bullish Trend Day) =====
        bool isHHHL = true;
        for (int i = 1; i < 4; i++)
        {
            if (first4[i].High <= first4[i - 1].High ||
                first4[i].Low <= first4[i - 1].Low)
            {
                isHHHL = false;
                break;
            }
        }

        if (isHHHL)
        {
            // Check retracements (must be < 15%)
            var totalMove = first4[3].High - first4[0].Low;
            var maxRetracement = first4.Max(c => c.Low) - first4.Min(c => c.Low);
            if (totalMove > 0 && maxRetracement / totalMove > 0.15m)
                isHHHL = false;
        }

        // ===== CHECK LHLL (Bearish Trend Day) =====
        bool isLHLL = true;
        for (int i = 1; i < 4; i++)
        {
            if (first4[i].Low >= first4[i - 1].Low ||
                first4[i].High >= first4[i - 1].High)
            {
                isLHLL = false;
                break;
            }
        }

        if (isLHLL)
        {
            var totalMove = first4[0].High - first4[3].Low;
            var maxBounce = first4.Max(c => c.High) - first4.Min(c => c.High);
            if (totalMove > 0 && maxBounce / totalMove > 0.15m)
                isLHLL = false;
        }

        // Must be after 10:00 AM
        if (DateTime.Now.TimeOfDay < new TimeSpan(10, 0, 0))
            return Task.FromResult<SignalEvaluation?>(null);

        var range = first4[3].High - first4[0].Low;

        // ===== BULLISH TREND DAY =====
        if (isHHHL)
        {
            var entry = Math.Round(first4[3].Close, 2);
            var sl = Math.Round(first4[0].Low - 15, 2);
            var t1 = Math.Round(entry + range * 1.5m, 2);
            var t2 = Math.Round(entry + range * 2.5m, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Trend Day Breakout (Bullish): HHHL detected. Range: {range:F2} points",
                10m));
        }

        // ===== BEARISH TREND DAY =====
        if (isLHLL)
        {
            var entry = Math.Round(first4[3].Close, 2);
            var sl = Math.Round(first4[0].High + 15, 2);
            var t1 = Math.Round(entry - range * 1.5m, 2);
            var t2 = Math.Round(entry - range * 2.5m, 2);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Trend Day Breakout (Bearish): LHLL detected. Range: {range:F2} points",
                10m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}