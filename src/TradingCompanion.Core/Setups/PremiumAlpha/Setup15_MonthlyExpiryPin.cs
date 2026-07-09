using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 15: Monthly Expiry Pin (Alpha)
/// Frequency: ~12/year
/// Win Rate: 81%
/// Risk:Reward: 1:6+
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - Keep monthly expiry + pinbar logic
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup15_MonthlyExpiryPin : SetupBase
{
    public override SetupType Type => SetupType.Setup15_MonthlyExpiryPin;
    public override int Priority => 15;
    public override decimal BaseWinRate => 81m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Thursday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(11, 0, 0), new TimeSpan(11, 15, 0));

    private readonly List<decimal> _weeklySupport = new() { 24000, 23300, 22100 };

    public Setup15_MonthlyExpiryPin(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup15_MonthlyExpiryPin> logger)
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
        if (candles.Count < 2) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // Check if price is at weekly support
        var atSupport = _weeklySupport.Any(s =>
            Math.Abs(currentCandle.Low - s) < 30);

        if (!atSupport) return Task.FromResult<SignalEvaluation?>(null);

        // Must form a bullish pinbar
        if (!currentCandle.IsPinbar || !currentCandle.IsBullish)
            return Task.FromResult<SignalEvaluation?>(null);

        var support = _weeklySupport.First(s => Math.Abs(currentCandle.Low - s) < 30);

        var entry = Math.Round(currentCandle.Close, 2);
        var sl = Math.Round(entry - StopLossPoints, 2);
        var (t1, t2) = CalculateTargets(entry, sl, minT1: 60, minT2: 70);

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            SignalType.BuyCall,
            entry,
            sl,
            t1,
            t2,
            $"Monthly Expiry Pin: Bullish pinbar at support {support:F2}",
            15m));
    }
}
