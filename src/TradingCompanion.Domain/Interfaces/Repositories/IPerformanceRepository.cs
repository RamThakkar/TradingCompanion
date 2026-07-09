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

    // Aliases used by PerformanceService
    Task<PerformanceDaily?> GetDailyPerformanceAsync(string symbolCode, DateTime date);
    Task<IReadOnlyList<PerformanceDaily>> GetPerformanceRangeAsync(string symbolCode, DateTime startDate, DateTime endDate);

    // ===== SETUP ACCURACY =====
    Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths);
    Task<IReadOnlyList<SetupAccuracy>> GetAllSetupAccuraciesAsync();
    Task UpdateSetupAccuracyAsync(SetupAccuracy accuracy);

    // ===== PERFORMANCE DAILY =====
    Task AddPerformanceDailyAsync(PerformanceDaily performance);
    Task UpdatePerformanceDailyAsync(PerformanceDaily performance);
}