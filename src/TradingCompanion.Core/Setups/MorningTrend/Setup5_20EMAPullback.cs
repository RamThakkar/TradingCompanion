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
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - ADX must be > 25 (strong trend required for pullback to work)
/// - Keep existing EMA pullback logic
/// - ATR-based dynamic SL/Targets (scales per symbol: NIFTY ~35, BANKNIFTY ~90, SENSEX ~120)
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
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 20) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles[candles.Count - 2];
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // EMA must be valid
        if (ema <= 0) return Task.FromResult<SignalEvaluation?>(null);

        // Determine trend from price action (NOT from cached regime/ADX)
        // If last 3-4 candles making HH/HL → bullish trend
        // If last 3-4 candles making LH/LL → bearish trend
        var last4 = candles.Skip(candles.Count - 5).Take(4).ToList();
        var isUptrend = last4.Count >= 3 &&
            last4[^1].Low > last4[^3].Low &&  // Higher lows
            currentCandle.Close > ema;          // Price above EMA = bullish
        var isDowntrend = last4.Count >= 3 &&
            last4[^1].High < last4[^3].High && // Lower highs
            currentCandle.Close < ema;           // Price below EMA = bearish

        // ===== BULLISH SETUP: Price pulls back TO EMA and bounces =====
        if (isUptrend)
        {
            // Price must touch or come very close to EMA (within 0.3% of EMA)
            var distanceToEma = Math.Abs(currentCandle.Low - ema);
            var tolerance = ema * 0.003m; // 0.3% tolerance
            if (distanceToEma > tolerance) return Task.FromResult<SignalEvaluation?>(null);

            // Bounce confirmation: current candle must close ABOVE EMA
            if (currentCandle.Close <= ema) return Task.FromResult<SignalEvaluation?>(null);

            // Candle must show buying (bullish close, body > 30% of range)
            if (!currentCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);
            if (currentCandle.BodyRatio < 0.30m) return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"20 EMA Pullback: Price touched EMA {ema:F0} and bounced. Uptrend (HH/HL). Body: {currentCandle.BodyRatio:P0}",
                8m, candles, dailyData));
        }

        // ===== BEARISH SETUP: Price rallies TO EMA and rejects =====
        if (isDowntrend)
        {
            var distanceToEma = Math.Abs(currentCandle.High - ema);
            var tolerance = ema * 0.003m;
            if (distanceToEma > tolerance) return Task.FromResult<SignalEvaluation?>(null);

            // Rejection: current candle must close BELOW EMA
            if (currentCandle.Close >= ema) return Task.FromResult<SignalEvaluation?>(null);

            // Candle must show selling (bearish close, body > 30% of range)
            if (!currentCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);
            if (currentCandle.BodyRatio < 0.30m) return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"20 EMA Pullback: Price tested EMA {ema:F0} and rejected. Downtrend (LH/LL). Body: {currentCandle.BodyRatio:P0}",
                8m, candles, dailyData));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
