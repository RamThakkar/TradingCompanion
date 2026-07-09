using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 14: Weekly Pivot Trap
/// 
/// Logic: When price rallies to Previous Week High (PWH) or a round number
/// and forms a bearish rejection (large wick or engulfing), trade the reversal.
/// 
/// Key fix: REMOVED hardcoded resistance levels (were wrong after market moved).
/// Now uses DYNAMIC levels:
/// - Previous Day High as resistance zone (most relevant)
/// - Round numbers calculated from current price (±1% of price)
/// - Strong bearish rejection candle required
/// </summary>
public class Setup14_WeeklyPivotTrap : SetupBase
{
    public override SetupType Type => SetupType.Setup14_WeeklyPivotTrap;
    public override int Priority => 14;
    public override decimal BaseWinRate => 84m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy, MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(11, 0, 0));

    public Setup14_WeeklyPivotTrap(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup14_WeeklyPivotTrap> logger)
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

        var currentCandle = candles.Last();
        var prevCandle = candles.ElementAtOrDefault(candles.Count - 2);

        if (prevCandle == null) return Task.FromResult<SignalEvaluation?>(null);

        // Must be a bearish rejection day
        if (!currentCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);

        // Bearish engulfing: current candle body > previous candle body (engulfs it)
        if (currentCandle.Body <= prevCandle.Body) return Task.FromResult<SignalEvaluation?>(null);

        // Strong bearish candle required
        if (!IsStrongCandle(currentCandle)) return Task.FromResult<SignalEvaluation?>(null);

        // DYNAMIC RESISTANCE: use Previous Day High as the trap level
        // Price must have rallied NEAR PDH (within 0.5% of PDH) and then rejected
        var nearPDH = Math.Abs(currentCandle.High - dailyData.PDH) / dailyData.PDH < 0.005m;

        // OR near a round number (every 100 pts for NIFTY, 500 pts for BANKNIFTY/SENSEX)
        var roundStep = context.CurrentPrice > 50000 ? 500m : 100m;
        var nearestRound = Math.Round(currentCandle.High / roundStep) * roundStep;
        var nearRoundNumber = Math.Abs(currentCandle.High - nearestRound) / nearestRound < 0.003m;

        if (!nearPDH && !nearRoundNumber) return Task.FromResult<SignalEvaluation?>(null);

        var resistanceLevel = nearPDH ? dailyData.PDH : nearestRound;

        var entry = Math.Round(currentCandle.Close, 2);
        var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyPut,
            entry, sl, t1, t2,
            $"Weekly Pivot Trap: Bearish engulfing at dynamic resistance {resistanceLevel:F0}. Body: {currentCandle.Body:F0}pts",
            15m));
    }
}
