using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for IndiaVIX entity operations
///</summary>
public interface IVIXRepository : IRepository<IndiaVIX>
{
    Task<IndiaVIX?> GetByDateAsync(DateTime date);
    Task<IReadOnlyList<IndiaVIX>> GetRangeAsync(DateTime startDate, DateTime endDate);
    Task<IndiaVIX?> GetLatestAsync();
    Task<decimal?> GetVIXValueAsync(DateTime date);
}