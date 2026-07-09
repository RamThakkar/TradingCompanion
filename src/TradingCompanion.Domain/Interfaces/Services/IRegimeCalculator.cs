using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Calculates market regime based on historical data
/// </summary>
public interface IRegimeCalculator
{
    Task<MarketRegime> CalculateRegimeAsync(
        string symbolCode,
        IReadOnlyList<DailyData> dailyData,
        IReadOnlyList<IndiaVIX> vixData);

    Task<RegimeScore> CalculateMonthlyScorecardAsync(
        string symbolCode,
        DateTime monthEndDate);

    Task<bool> ShouldUpdateRegimeAsync(string symbolCode);
    Task SaveRegimeAsync(RegimeLog regimeLog);
}

/// <summary>
/// Regime scorecard details
/// </summary>
public class RegimeScore
{
    public int TotalScore { get; set; }
    public MarketRegime Regime { get; set; }
    public decimal MonthlyRangePercent { get; set; }
    public decimal ADXAverage { get; set; }
    public decimal EMAPercentage { get; set; }
    public decimal VIXAverage { get; set; }
    public bool IsValid { get; set; }
}