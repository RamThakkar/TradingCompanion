using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.SecondHalf;

/// <summary>
/// Setup 9: 2:00 PM Reversal
/// Time: 2:00 PM
/// Frequency: ~55% of days
/// Win Rate: 68%
/// 
/// DISABLED: 0% win rate in backtesting. Needs fundamental redesign.
/// The mean-reversion at 2PM hypothesis does not work in current market conditions.
/// </summary>
public class Setup9_2PMReversal : SetupBase
{
    public override SetupType Type => SetupType.Setup9_2PMReversal;
    public override int Priority => 9;
    public override decimal BaseWinRate => 68m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.Choppy };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(14, 0, 0), new TimeSpan(14, 15, 0));

    public Setup9_2PMReversal(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup9_2PMReversal> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        // DISABLED: 0% win rate in backtesting. Needs fundamental redesign.
        return Task.FromResult<SignalEvaluation?>(null);
    }
}
