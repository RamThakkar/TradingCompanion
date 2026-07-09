using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for RegimeLog entity operations
/// </summary>
public interface IRegimeRepository : IRepository<RegimeLog>
{
    Task<RegimeLog?> GetCurrentRegimeAsync(string symbolCode);
    Task<RegimeLog?> GetRegimeForDateAsync(string symbolCode, DateTime date);
    Task<IReadOnlyList<RegimeLog>> GetRegimeHistoryAsync(string symbolCode, int count);
    Task<MarketRegime?> GetRegimeValueAsync(string symbolCode, DateTime date);
}