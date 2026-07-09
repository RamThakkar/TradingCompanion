using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Calculates dynamic probability scores based on historical performance
/// </summary>
public interface IProbabilityEngine
{
    Task<ProbabilityScore> CalculateProbabilityAsync(
        string symbolCode,
        SetupType setup,
        MarketContext context);

    Task UpdateSetupAccuracyAsync(
        string setupType,
        bool wasSuccessful,
        decimal riskReward);

    Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths = 6);
    Task RefreshAllAccuracyScoresAsync();
}

/// <summary>
/// Probability score details
/// </summary>
public class ProbabilityScore
{
    public SetupType Setup { get; set; }
    public decimal BaseWinRate { get; set; }          // Historical win rate
    public decimal RecentWinRate6M { get; set; }      // Last 6 months
    public decimal RecentWinRate12M { get; set; }     // Last 12 months
    public decimal CurrentMonthWinRate { get; set; }  // Current month
    public decimal FinalScore { get; set; }           // Combined score 0-100
    public int TotalSignals { get; set; }
    public decimal AvgRiskReward { get; set; }
    public string Recommendation { get; set; } = string.Empty;
}