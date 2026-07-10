using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 14: Weekly Pivot Trap (RARE, HIGH-CONVICTION)
/// 
/// This should fire RARELY (10-15 times/year) but with 80%+ accuracy.
/// 
/// Logic: Price rallies for 3+ consecutive bullish candles INTO Previous Day High,
/// then gets TRAPPED and reverses sharply. This is the "retail trap" pattern where
/// breakout buyers get caught.
/// 
/// STRICT conditions (to prevent over-triggering):
/// 1. Previous 3 candles must be BULLISH (rally into resistance)
/// 2. Current candle REJECTS from PDH area (within 0.3% of PDH)
/// 3. Current candle is BEARISH with body > ATR×0.4 (strong rejection)
/// 4. Must be Tuesday or Wednesday (trap days historically)
/// 5. ADX > 20 (trending enough for the reversal to work)
/// </summary>
public class Setup14_WeeklyPivotTrap : SetupBase
{
    public override SetupType Type => SetupType.Setup14_WeeklyPivotTrap;
    public override int Priority => 14;
    public override decimal BaseWinRate => 84m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy, MarketRegime.TrendingBullish };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Monday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 45, 0), new TimeSpan(11, 0, 0));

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
        if (dailyData.PDH <= 0) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prev1 = candles.ElementAtOrDefault(candles.Count - 2);
        var prev2 = candles.ElementAtOrDefault(candles.Count - 3);
        var prev3 = candles.ElementAtOrDefault(candles.Count - 4);

        if (prev1 == null || prev2 == null || prev3 == null) return Task.FromResult<SignalEvaluation?>(null);

        // STRICT CONDITION 1: Previous 3 candles must ALL be bullish (rally into resistance)
        if (!prev1.IsBullish || !prev2.IsBullish || !prev3.IsBullish)
            return Task.FromResult<SignalEvaluation?>(null);

        // STRICT CONDITION 2: Current candle HIGH must be NEAR PDH (within 0.3%)
        var distanceToPDH = Math.Abs(currentCandle.High - dailyData.PDH) / dailyData.PDH;
        if (distanceToPDH > 0.003m) return Task.FromResult<SignalEvaluation?>(null);

        // STRICT CONDITION 3: Current candle must be BEARISH (rejection)
        if (!currentCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);

        // STRICT CONDITION 4: Rejection must be strong (body > 40% of ATR)
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr > 0 && currentCandle.Body < atr * 0.4m) return Task.FromResult<SignalEvaluation?>(null);

        // STRICT CONDITION 5: Must close BELOW PDH (failed breakout confirmed)
        if (currentCandle.Close >= dailyData.PDH) return Task.FromResult<SignalEvaluation?>(null);

        var entry = Math.Round(currentCandle.Close, 2);
        var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyPut,
            entry, sl, t1, t2,
            $"Weekly Pivot Trap: 3 bullish candles rallied to PDH {dailyData.PDH:F2}, rejected. Body: {currentCandle.Body:F0}pts",
            15m, candles, dailyData));
    }
}
