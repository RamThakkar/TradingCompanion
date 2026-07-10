using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningTrend;

/// <summary>
/// Setup 4: 10:00 AM Breakout
/// Time: 10:15 AM - 11:00 AM
/// Frequency: ~65% of days
/// Win Rate: 58%
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - IsTrendAligned check using 20 EMA
/// - Range (10AM high - 10AM low) must be > 25% ATR
/// - ATR-based dynamic SL/Targets (scales per symbol: NIFTY ~35, BANKNIFTY ~90, SENSEX ~120)
/// </summary>
public class Setup4_10AMBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup4_10AMBreakout;
    public override int Priority => 4;
    public override decimal BaseWinRate => 58m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Monday, DayOfWeek.Tuesday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(10, 15, 0), new TimeSpan(11, 0, 0));

    public Setup4_10AMBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup4_10AMBreakout> logger)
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

        if (candles.Count < 4) return Task.FromResult<SignalEvaluation?>(null);

        // Get the 9:15 - 10:00 AM range candles
        var rangeCandles = candles.Where(c =>
            c.Timestamp.TimeOfDay >= new TimeSpan(9, 15, 0) &&
            c.Timestamp.TimeOfDay <= new TimeSpan(10, 0, 0)).ToList();

        if (rangeCandles.Count < 3) return Task.FromResult<SignalEvaluation?>(null);

        var rangeHigh = rangeCandles.Max(c => c.High);
        var rangeLow = rangeCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Range must be meaningful for this symbol (> 25% ATR)
        var atr = _indicatorService.CalculateATR(candles, 14);
        var minRange = atr * 0.25m;
        if (minRange < 10) minRange = 10;
        if (range < minRange) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles.ElementAtOrDefault(candles.Count - 2);

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH BREAKOUT =====
        if (currentCandle.Close > rangeHigh &&
            IsStrongCandle(currentCandle) &&
            (prevCandle == null || prevCandle.Close <= rangeHigh))
        {
            if (!IsTrendAligned(SignalType.BuyCall, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"10:00 AM Breakout: Price broke above range high at {rangeHigh:F2}. Range: {range:F0}pts",
                5m));
        }

        // ===== BEARISH BREAKOUT =====
        if (currentCandle.Close < rangeLow &&
            IsStrongCandle(currentCandle) &&
            (prevCandle == null || prevCandle.Close >= rangeLow))
        {
            if (!IsTrendAligned(SignalType.BuyPut, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"10:00 AM Breakout: Price broke below range low at {rangeLow:F2}. Range: {range:F0}pts",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
