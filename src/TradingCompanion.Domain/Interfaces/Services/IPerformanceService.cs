using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Calculates and manages performance metrics
/// </summary>
public interface IPerformanceService
{
    Task<PerformanceSummary> GetTodayPerformanceAsync(string symbolCode);
    Task<PerformanceSummary> GetWeekPerformanceAsync(string symbolCode);
    Task<PerformanceSummary> GetMonthPerformanceAsync(string symbolCode);
    Task<PerformanceSummary> GetYearPerformanceAsync(string symbolCode);

    Task<IReadOnlyList<PerformanceDaily>> GetPerformanceHistoryAsync(
        string symbolCode,
        DateTime startDate,
        DateTime endDate);

    Task<IReadOnlyList<SetupAccuracy>> GetAllSetupAccuracyAsync();
    Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths);

    Task UpdateDailyPerformanceAsync(string symbolCode, DateTime date);
    Task RecalculateAllMetricsAsync(string symbolCode);
}

/// <summary>
/// Performance summary
/// </summary>
public class PerformanceSummary
{
    public string Symbol { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;  // Today, Week, Month, Year
    public int TotalTrades { get; set; }
    public int WinningTrades { get; set; }
    public int LosingTrades { get; set; }
    public decimal WinRate { get; set; }
    public decimal NetProfitPoints { get; set; }
    public decimal AvgRiskReward { get; set; }
    public decimal BestTrade { get; set; }
    public decimal WorstTrade { get; set; }
    public decimal SharpeRatio { get; set; }
    public decimal ProfitFactor { get; set; }
}