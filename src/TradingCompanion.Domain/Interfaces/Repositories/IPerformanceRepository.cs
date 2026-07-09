using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for PerformanceDaily entity operations
/// </summary>
public interface IPerformanceRepository : IRepository<PerformanceDaily>
{
    Task<PerformanceDaily?> GetByDateAsync(string symbolCode, DateTime date);
    Task<IReadOnlyList<PerformanceDaily>> GetRangeAsync(string symbolCode, DateTime startDate, DateTime endDate);
    Task<PerformanceDaily?> GetLatestAsync(string symbolCode);

    // ===== SETUP ACCURACY =====
    Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths);
    Task UpdateSetupAccuracyAsync(SetupAccuracy accuracy);

    // ===== PERFORMANCE DAILY =====
    Task AddPerformanceDailyAsync(PerformanceDaily performance);
    Task UpdatePerformanceDailyAsync(PerformanceDaily performance);
}