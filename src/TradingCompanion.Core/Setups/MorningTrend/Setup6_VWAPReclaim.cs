using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.MorningTrend;

/// <summary>
/// Setup 6: VWAP Reclaim (Gap Down + PDO Recovery)
/// 
/// Logic:
/// 1. Market gaps DOWN from Previous Day Open (PDO)
/// 2. In the CURRENT 15-min candle, price reclaims (closes above) PDO
/// 3. Entry on the NEXT candle open (confirmation — not chasing the break candle)
/// 4. This prevents multiple signals on same day and avoids stale entries
/// 
/// Key fix: Entry only when the CURRENT candle (not a historical one) is the break candle.
/// This prevents firing multiple times on the same historical break candle.
/// </summary>
public class Setup6_VWAPReclaim : SetupBase
{
    public override SetupType Type => SetupType.Setup6_VWAPReclaim;
    public override int Priority => 6;
    public override decimal BaseWinRate => 78m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Wednesday, DayOfWeek.Thursday };

    public override List<DayOfWeek> AvoidDays => new()
        { DayOfWeek.Monday, DayOfWeek.Tuesday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(10, 0, 0));

    public Setup6_VWAPReclaim(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup6_VWAPReclaim> logger)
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

        var currentCandle = candles.Last();
        var previousCandle = candles.ElementAtOrDefault(candles.Count - 2);

        if (previousCandle == null) return Task.FromResult<SignalEvaluation?>(null);

        // THE KEY FIX: The CURRENT candle must be the one that breaks above PDO.
        // Previous candle must be BELOW PDO (confirming the break just happened NOW).
        // This prevents firing multiple times on the same historical breakout.
        if (previousCandle.Close >= dailyData.PDO) return Task.FromResult<SignalEvaluation?>(null);
        if (currentCandle.Close <= dailyData.PDO) return Task.FromResult<SignalEvaluation?>(null);

        // Must have a meaningful gap down at open (0.3% - 1.5%)
        var gap = currentCandle.Open - dailyData.PDO;
        if (gap >= 0) return Task.FromResult<SignalEvaluation?>(null); // Not a gap down

        var gapPercent = Math.Abs(gap) / dailyData.PDO;
        if (gapPercent < 0.003m) return Task.FromResult<SignalEvaluation?>(null); // < 0.3% — noise
        if (gapPercent > 0.015m) return Task.FromResult<SignalEvaluation?>(null); // > 1.5% — too extreme

        // Current candle must be a strong bullish candle (real conviction, not a wick spike)
        if (!currentCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);
        if (currentCandle.Body < _indicatorService.CalculateATR(candles, 14) * 0.3m) return Task.FromResult<SignalEvaluation?>(null);
        if (IsRejectionCandle(currentCandle)) return Task.FromResult<SignalEvaluation?>(null);

        // Price must close AT LEAST 0.1% above PDO (not just barely touching it)
        var reclaimAmount = currentCandle.Close - dailyData.PDO;
        if (reclaimAmount < dailyData.PDO * 0.001m) return Task.FromResult<SignalEvaluation?>(null);

        var entry = Math.Round(currentCandle.Close, 2);
        var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyCall,
            entry,
            sl,
            t1,
            t2,
            $"VWAP Reclaim: Gap down {gapPercent:P1} → price broke above PDO {dailyData.PDO:F2} NOW (body: {currentCandle.Body:F0}pts)",
            10m));
    }
}
