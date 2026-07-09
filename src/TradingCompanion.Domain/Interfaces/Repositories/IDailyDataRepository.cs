using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for DailyData entity operations
/// </summary>
public interface IDailyDataRepository : IRepository<DailyData>
{
    Task<DailyData?> GetByDateAsync(string symbolCode, DateTime date);
    Task<IReadOnlyList<DailyData>> GetRangeAsync(string symbolCode, DateTime startDate, DateTime endDate);
    Task<DailyData?> GetLatestAsync(string symbolCode);
    Task<decimal> GetEMA20Async(string symbolCode, DateTime date);
    Task<decimal> GetADXAsync(string symbolCode, DateTime date);
    Task<decimal> GetATRAsync(string symbolCode, DateTime date);
}