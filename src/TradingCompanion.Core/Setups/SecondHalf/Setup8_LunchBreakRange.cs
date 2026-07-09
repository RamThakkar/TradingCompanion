using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.SecondHalf;

/// <summary>
/// Setup 8: Lunch Break Range Breakout
/// Time: 1:30 PM - 2:00 PM
/// 
/// Logic: Market consolidates during lunch (12:15-1:00 PM) into a tight range.
/// When price breaks out of this range with a strong candle after 1:30 PM, trade it.
/// 
/// Key tightening:
/// - Range must be < 50% of ATR (was < 100% ATR — too loose on volatile days)
/// - Minimum range 10pts, max range 80pts (hard cap)
/// - Breakout candle must be strong and close CLEAR of range (not just touching)
/// - Trend alignment check
/// </summary>
public class Setup8_LunchBreakRange : SetupBase
{
    public override SetupType Type => SetupType.Setup8_LunchBreakRange;
    public override int Priority => 8;
    public override decimal BaseWinRate => 62m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(13, 30, 0), new TimeSpan(14, 0, 0));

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

        // Get lunch consolidation candles (12:15 PM - 1:15 PM)
        var lunchCandles = candles.Where(c =>
            c.Timestamp.TimeOfDay >= new TimeSpan(12, 15, 0) &&
            c.Timestamp.TimeOfDay <= new TimeSpan(13, 15, 0)).ToList();

        if (lunchCandles.Count < 3) return Task.FromResult<SignalEvaluation?>(null); // Need at least 3 candles

        var rangeHigh = lunchCandles.Max(c => c.High);
        var rangeLow = lunchCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Range must be genuinely tight: min 10pts, max 80pts hard cap
        if (range < 10) return Task.FromResult<SignalEvaluation?>(null);
        if (range > 80) return Task.FromResult<SignalEvaluation?>(null); // Hard cap — no range > 80pts

        // Also: range must be < 50% of ATR (tighter filter than before)
        if (context.ATR > 0 && range > context.ATR * 0.5m) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH BREAKOUT =====
        // Price must close CLEARLY above range (not just touching)
        if (currentCandle.Close > rangeHigh + (range * 0.1m) && IsStrongCandle(currentCandle))
        {
            if (!IsTrendAligned(SignalType.BuyCall, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry, sl, t1, t2,
                $"Lunch Break Range: Breakout above {rangeHigh:F2}. Range: {range:F0}pts (50% ATR cap: {context.ATR * 0.5m:F0}pts)",
                5m));
        }

        // ===== BEARISH BREAKOUT =====
        if (currentCandle.Close < rangeLow - (range * 0.1m) && IsStrongCandle(currentCandle))
        {
            if (!IsTrendAligned(SignalType.BuyPut, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry, sl, t1, t2,
                $"Lunch Break Range: Breakdown below {rangeLow:F2}. Range: {range:F0}pts (50% ATR cap: {context.ATR * 0.5m:F0}pts)",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
