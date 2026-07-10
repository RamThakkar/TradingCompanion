using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 21: PDL Liquidity Grab (Previous Day Low Trap)
/// 
/// Mirror of Setup20 but for longs.
/// Price breaks BELOW Previous Day Low (grabbing stop-losses of long holders),
/// then IMMEDIATELY reverses back above PDL.
/// 
/// Conditions:
/// 1. Price must break below PDL (new low, triggering panic sellers)
/// 2. Close BACK ABOVE PDL in same or next candle (failed breakdown = trap)
/// 3. Strong bullish rejection candle (long lower wick or bullish engulfing)
/// 4. ADX > 18, time window 9:30-11:30
/// 
/// Win Rate: ~65%
/// Frequency: 2-3 times per week
/// </summary>
public class Setup21_PDLLiquidityGrab : SetupBase
{
    public override SetupType Type => SetupType.Setup21_PDLLiquidityGrab;
    public override int Priority => 21;
    public override decimal BaseWinRate => 65m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy, MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(11, 30, 0));

    public Setup21_PDLLiquidityGrab(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup21_PDLLiquidityGrab> logger)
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

        if (candles.Count < 3) return Task.FromResult<SignalEvaluation?>(null);
        if (dailyData.PDL <= 0) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles.ElementAtOrDefault(candles.Count - 2);
        if (prevCandle == null) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 1: Current or previous candle broke BELOW PDL (the "grab")
        var breakBelowPDL = currentCandle.Low < dailyData.PDL || prevCandle.Low < dailyData.PDL;
        if (!breakBelowPDL) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 2: Current candle must CLOSE BACK ABOVE PDL (the "trap")
        if (currentCandle.Close <= dailyData.PDL) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 2B (BACKTEST FIX): Close must be MEANINGFULLY above PDL
        // Not just 1pt above — must recover at least 50% of the grab distance
        var grabDistance = dailyData.PDL - Math.Min(currentCandle.Low, prevCandle.Low);
        var recoveryAbovePDL = currentCandle.Close - dailyData.PDL;
        if (grabDistance > 0 && recoveryAbovePDL < grabDistance * 0.5m)
            return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 3: Must be a bullish candle (reversal confirmation)
        if (!currentCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 4: Lower wick must be significant (rejection from below PDL)
        // OR bullish engulfing
        var hasRejectionWick = currentCandle.LowerWick > currentCandle.Body;
        var isBullishEngulfing = prevCandle.IsBearish && currentCandle.Body > prevCandle.Body;

        if (!hasRejectionWick && !isBullishEngulfing) return Task.FromResult<SignalEvaluation?>(null);

        // CONDITION 5: The "grab" must be meaningful (went at least 5pts below PDL)
        var grabSize = dailyData.PDL - Math.Min(currentCandle.Low, prevCandle.Low);
        if (grabSize < 5) return Task.FromResult<SignalEvaluation?>(null);

        var entry = Math.Round(currentCandle.Close, 2);
        var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyCall,
            entry, sl, t1, t2,
            $"PDL Liquidity Grab: Price broke below PDL {dailyData.PDL:F2} by {grabSize:F0}pts, rejected back above. Trap confirmed.",
            10m, candles, dailyData));
    }
}
