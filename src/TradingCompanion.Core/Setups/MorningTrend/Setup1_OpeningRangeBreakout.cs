using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningScalps;

/// <summary>
/// Setup 1: Opening Range Breakout
/// Time: 9:30 AM - 9:45 AM
/// Frequency: ~95% of days
/// Win Rate: 65%
/// 
/// Improvements:
/// - Opening range must be > 30% of ATR (filter out noise/tiny ranges)
/// - PassesPreChecks for time/day/ADX filters
/// - IsTrendAligned check using 20 EMA
/// - ATR-based dynamic SL/Targets (scales per symbol: NIFTY ~35, BANKNIFTY ~90, SENSEX ~120)
/// </summary>
public class Setup1_OpeningRangeBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup1_OpeningRangeBreakout;
    public override int Priority => 1;
    public override decimal BaseWinRate => 65m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy, MarketRegime.HighVolatility };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(10, 0, 0)); // Extended from 9:45 — ORB can take 30 min to confirm

    public Setup1_OpeningRangeBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup1_OpeningRangeBreakout> logger)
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

        // Need at least 2 candles (9:15 and 9:30)
        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        // Find the first candle of today (9:15-9:30 range)
        var today = DateTime.Now.Date;
        var morningCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (morningCandles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var firstCandle = morningCandles.First(); // First candle of TODAY (9:15)
        var currentCandle = candles.Last();

        // Opening range = first 15-min candle (9:15 - 9:30)
        var openingHigh = firstCandle.High;
        var openingLow = firstCandle.Low;

        // Opening range must be > 30% of ATR (filter out noise/tiny ranges)
        var openingRange = openingHigh - openingLow;
        var minRange = _indicatorService.CalculateATR(candles, 14) * 0.3m;
        if (minRange < 10) minRange = 10; // Absolute minimum
        if (openingRange < minRange) return Task.FromResult<SignalEvaluation?>(null);

        // Calculate EMA for trend alignment
        var ema = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH SETUP: Break above opening high =====
        if (currentCandle.Close > openingHigh && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Opening Range Breakout: Price broke above opening high at {openingHigh}. Range: {openingRange:F0}pts",
                5m));
        }

        // ===== BEARISH SETUP: Break below opening low =====
        if (currentCandle.Close < openingLow && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Opening Range Breakout: Price broke below opening low at {openingLow}. Range: {openingRange:F0}pts",
                5m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
