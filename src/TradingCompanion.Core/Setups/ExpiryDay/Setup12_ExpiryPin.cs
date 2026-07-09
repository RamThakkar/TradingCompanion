using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.ExpiryDay;

/// <summary>
/// Setup 12: Expiry Pin (Max Pain)
/// Time: 11:00 AM (Monthly Expiry)
/// Frequency: ~12/year
/// Win Rate: 72%
/// Risk:Reward: 1:6+
/// 
/// Improvements:
/// - PassesPreChecks for time/day/ADX filters
/// - Keep monthly expiry + pinbar at support logic
/// - Standard 40pt SL with dynamic targets (min T1:60, T2:70)
/// </summary>
public class Setup12_ExpiryPin : SetupBase
{
    public override SetupType Type => SetupType.Setup12_ExpiryPin;
    public override int Priority => 12;
    public override decimal BaseWinRate => 72m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.HighVolatility };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Thursday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(11, 0, 0), new TimeSpan(11, 15, 0));

    // Weekly support levels (will be configured via appsettings)
    private readonly List<decimal> _weeklySupport = new() { 24000, 23300, 22100 };

    public Setup12_ExpiryPin(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup12_ExpiryPin> logger)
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

        // Must form a bullish pinbar at support
        if (!currentCandle.IsPinbar || !currentCandle.IsBullish)
            return Task.FromResult<SignalEvaluation?>(null);

        if (currentCandle.LowerWick < currentCandle.Body * 2)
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
            $"Expiry Pin: Bullish pinbar at weekly support {support:F2}",
            15m));
    }
}
