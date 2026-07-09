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
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - IsTrendAligned check using 20 EMA
/// - ADX > 25 required (trend day needs strong ADX)
/// - Fixed: uses context.CurrentTime instead of DateTime.Now
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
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

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(10, 0, 0), new TimeSpan(11, 30, 0));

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
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 5) return Task.FromResult<SignalEvaluation?>(null);

        // ADX > 25 required (trend day needs strong ADX)
        if (context.ADX < 25) return Task.FromResult<SignalEvaluation?>(null);

        // Get first 4 candles (9:15, 9:30, 9:45, 10:00)
        var first4 = candles.Take(4).ToList();
        if (first4.Count < 4) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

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

        // Must be after 10:00 AM (use context.CurrentTime, NOT DateTime.Now)
        if (context.CurrentTime < new TimeSpan(10, 0, 0))
            return Task.FromResult<SignalEvaluation?>(null);

        var range = first4[3].High - first4[0].Low;

        // ===== BULLISH TREND DAY =====
        if (isHHHL)
        {
            if (!IsTrendAligned(SignalType.BuyCall, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(first4[3].Close, 2);
            var sl = Math.Round(entry - StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Trend Day Breakout (Bullish): HHHL detected. Range: {range:F2} points. ADX: {context.ADX:F1}",
                10m));
        }

        // ===== BEARISH TREND DAY =====
        if (isLHLL)
        {
            if (!IsTrendAligned(SignalType.BuyPut, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(first4[3].Close, 2);
            var sl = Math.Round(entry + StopLossPoints, 2);
            var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Trend Day Breakout (Bearish): LHLL detected. Range: {range:F2} points. ADX: {context.ADX:F1}",
                10m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
