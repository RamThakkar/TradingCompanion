using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Calculates and manages performance metrics from trade journal data.
/// </summary>
public class PerformanceService : IPerformanceService
{
    private readonly IPerformanceRepository _performanceRepository;
    private readonly ILogger<PerformanceService> _logger;

    public PerformanceService(
        IPerformanceRepository performanceRepository,
        ILogger<PerformanceService> logger)
    {
        _performanceRepository = performanceRepository;
        _logger = logger;
    }

    public async Task<PerformanceSummary> GetTodayPerformanceAsync(string symbolCode)
    {
        var today = DateTime.UtcNow.Date;
        var perf = await _performanceRepository.GetDailyPerformanceAsync(symbolCode, today);

        if (perf == null)
        {
            return new PerformanceSummary
            {
                Symbol = symbolCode,
                Period = "Today",
                TotalTrades = 0,
                WinRate = 0
            };
        }

        return MapToSummary(perf, "Today");
    }

    public async Task<PerformanceSummary> GetWeekPerformanceAsync(string symbolCode)
    {
        var today = DateTime.UtcNow.Date;
        var weekStart = today.AddDays(-(int)today.DayOfWeek + 1); // Monday
        var history = await _performanceRepository.GetPerformanceRangeAsync(symbolCode, weekStart, today);

        return AggregatePerformance(symbolCode, "Week", history);
    }

    public async Task<PerformanceSummary> GetMonthPerformanceAsync(string symbolCode)
    {
        var today = DateTime.UtcNow.Date;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var history = await _performanceRepository.GetPerformanceRangeAsync(symbolCode, monthStart, today);

        return AggregatePerformance(symbolCode, "Month", history);
    }

    public async Task<PerformanceSummary> GetYearPerformanceAsync(string symbolCode)
    {
        var today = DateTime.UtcNow.Date;
        var yearStart = new DateTime(today.Year, 1, 1);
        var history = await _performanceRepository.GetPerformanceRangeAsync(symbolCode, yearStart, today);

        return AggregatePerformance(symbolCode, "Year", history);
    }

    public async Task<IReadOnlyList<PerformanceDaily>> GetPerformanceHistoryAsync(
        string symbolCode, DateTime startDate, DateTime endDate)
    {
        return await _performanceRepository.GetPerformanceRangeAsync(symbolCode, startDate, endDate);
    }

    public async Task<IReadOnlyList<SetupAccuracy>> GetAllSetupAccuracyAsync()
    {
        return await _performanceRepository.GetAllSetupAccuraciesAsync();
    }

    public async Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths)
    {
        return await _performanceRepository.GetSetupAccuracyAsync(setupType, windowMonths);
    }

    public async Task UpdateDailyPerformanceAsync(string symbolCode, DateTime date)
    {
        _logger.LogInformation("Updating daily performance for {Symbol} on {Date:yyyy-MM-dd}", symbolCode, date);
        // This would aggregate trade journal entries for the day
        // TODO: Implement when trade execution is live
        await Task.CompletedTask;
    }

    public async Task RecalculateAllMetricsAsync(string symbolCode)
    {
        _logger.LogInformation("Recalculating all metrics for {Symbol}", symbolCode);
        // TODO: Full recalculation from trade journal
        await Task.CompletedTask;
    }

    private static PerformanceSummary MapToSummary(PerformanceDaily perf, string period)
    {
        return new PerformanceSummary
        {
            Symbol = perf.Symbol?.Code ?? string.Empty,
            Period = period,
            TotalTrades = perf.TotalTrades,
            WinningTrades = perf.WinningTrades,
            LosingTrades = perf.LosingTrades,
            WinRate = perf.WinRate,
            NetProfitPoints = perf.NetProfitPoints,
            AvgRiskReward = perf.AvgRiskReward
        };
    }

    private static PerformanceSummary AggregatePerformance(
        string symbolCode, string period, IReadOnlyList<PerformanceDaily> history)
    {
        if (!history.Any())
        {
            return new PerformanceSummary
            {
                Symbol = symbolCode,
                Period = period,
                TotalTrades = 0,
                WinRate = 0
            };
        }

        var totalTrades = history.Sum(h => h.TotalTrades);
        var winningTrades = history.Sum(h => h.WinningTrades);
        var losingTrades = history.Sum(h => h.LosingTrades);
        var netProfit = history.Sum(h => h.NetProfitPoints);

        return new PerformanceSummary
        {
            Symbol = symbolCode,
            Period = period,
            TotalTrades = totalTrades,
            WinningTrades = winningTrades,
            LosingTrades = losingTrades,
            WinRate = totalTrades > 0 ? (decimal)winningTrades / totalTrades * 100 : 0,
            NetProfitPoints = netProfit,
            AvgRiskReward = history.Average(h => h.AvgRiskReward),
            BestTrade = history.Max(h => h.TotalProfitPoints),
            WorstTrade = history.Min(h => h.TotalLossPoints) * -1,
            ProfitFactor = history.Sum(h => h.TotalLossPoints) != 0
                ? history.Sum(h => h.TotalProfitPoints) / Math.Abs(history.Sum(h => h.TotalLossPoints))
                : 0
        };
    }
}
