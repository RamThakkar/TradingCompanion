using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.ExpiryDay;

/// <summary>
/// Setup 11: Expiry Breakout
/// Time: 10:15 AM (Monthly Expiry)
/// Frequency: ~12/year
/// Win Rate: 68%
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - Keep expiry day check
/// - ATR-based dynamic SL/Targets (scales per symbol: NIFTY ~35, BANKNIFTY ~90, SENSEX ~120)
/// </summary>
public class Setup11_ExpiryBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup11_ExpiryBreakout;
    public override int Priority => 11;
    public override decimal BaseWinRate => 68m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday }; // All expiry days (Tue=NIFTY, Wed=BANKNIFTY, Thu=SENSEX)

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(10, 15, 0), new TimeSpan(10, 30, 0));

    public Setup11_ExpiryBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup11_ExpiryBreakout> logger)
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

        if (!context.IsMonthlyExpiry) return Task.FromResult<SignalEvaluation?>(null);
        if (candles.Count < 4) return Task.FromResult<SignalEvaluation?>(null);

        // Get 9:30 - 10:00 AM consolidation candles
        var consCandles = candles.Where(c =>
            c.Timestamp.TimeOfDay >= new TimeSpan(9, 30, 0) &&
            c.Timestamp.TimeOfDay <= new TimeSpan(10, 0, 0)).ToList();

        if (consCandles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var rangeHigh = consCandles.Max(c => c.High);
        var rangeLow = consCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Range must not be too wide
        if (range > 50) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // ===== BULLISH BREAKOUT =====
        if (currentCandle.Close > rangeHigh && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall,
                entry,
                sl,
                t1,
                t2,
                $"Expiry Breakout: Price broke above consolidation high at {rangeHigh:F2}. Range: {range:F0}pts",
                10m));
        }

        // ===== BEARISH BREAKOUT =====
        if (currentCandle.Close < rangeLow && IsStrongCandle(currentCandle))
        {
            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut,
                entry,
                sl,
                t1,
                t2,
                $"Expiry Breakout: Price broke below consolidation low at {rangeLow:F2}. Range: {range:F0}pts",
                10m));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }
}
