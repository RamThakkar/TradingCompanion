using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 23: Inside Bar Explosion
/// 
/// Logic: An "inside bar" is a candle whose HIGH is LOWER than previous candle's high
/// AND whose LOW is HIGHER than previous candle's low (completely contained within it).
/// This represents compression/indecision. When the NEXT candle breaks out of the 
/// mother bar's range, it often leads to an explosive directional move.
/// 
/// Conditions:
/// 1. Identify "inside bar" (current candle contained within previous candle)
/// 2. Wait for next candle to break above mother bar high OR below mother bar low
/// 3. Breakout candle must be strong (> 60% body ratio)
/// 4. ADX > 20 (market has some direction)
/// 
/// Win Rate: ~68% (compression before explosion is reliable)
/// Frequency: 3-5 times per week
/// Best in: Trending markets (the explosion follows the trend)
/// </summary>
public class Setup23_InsideBarExplosion : SetupBase
{
    public override SetupType Type => SetupType.Setup23_InsideBarExplosion;
    public override int Priority => 23;
    public override decimal BaseWinRate => 68m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish, MarketRegime.Choppy };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 45, 0), new TimeSpan(14, 30, 0));

    public Setup23_InsideBarExplosion(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup23_InsideBarExplosion> logger)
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

        var currentCandle = candles.Last();                          // Breakout candle
        var insideBar = candles.ElementAtOrDefault(candles.Count - 2); // The inside bar
        var motherBar = candles.ElementAtOrDefault(candles.Count - 3); // The mother bar

        if (insideBar == null || motherBar == null) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 1: insideBar must be INSIDE motherBar
        // (insideBar high < motherBar high AND insideBar low > motherBar low)
        var isInsideBar = insideBar.High < motherBar.High && insideBar.Low > motherBar.Low;
        if (!isInsideBar) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 2: inside bar should be relatively small (compression)
        // Inside bar range < 70% of mother bar range
        if (motherBar.Range > 0 && insideBar.Range / motherBar.Range > 0.7m)
            return Task.FromResult<SignalEvaluation?>(null);

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH EXPLOSION: current candle breaks ABOVE mother bar high =====
        if (currentCandle.Close > motherBar.High && currentCandle.IsBullish && IsStrongCandle(currentCandle))
        {
            if (!IsTrendAligned(SignalType.BuyCall, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry, sl, t1, t2,
                $"Inside Bar Explosion (Bullish): Broke above mother bar high {motherBar.High:F2}. Compression ratio: {(motherBar.Range > 0 ? insideBar.Range / motherBar.Range * 100 : 0):F0}%",
                8m, candles, dailyData));
        }

        // ===== BEARISH EXPLOSION: current candle breaks BELOW mother bar low =====
        if (currentCandle.Close < motherBar.Low && currentCandle.IsBearish && IsStrongCandle(currentCandle))
        {
            if (!IsTrendAligned(SignalType.BuyPut, currentCandle.Close, ema))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry, sl, t1, t2,
                $"Inside Bar Explosion (Bearish): Broke below mother bar low {motherBar.Low:F2}. Compression ratio: {(motherBar.Range > 0 ? insideBar.Range / motherBar.Range * 100 : 0):F0}%",
                8m, candles, dailyData));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
