using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for Candle entity operations
/// </summary>
public interface ICandleRepository : IRepository<Candle>
{
    Task<IReadOnlyList<Candle>> GetCandlesAsync(
        string symbolCode,
        TimeFrame timeframe,
        DateTime startDate,
        DateTime endDate);

    Task<IReadOnlyList<Candle>> GetLatestCandlesAsync(
        string symbolCode,
        TimeFrame timeframe,
        int count);

    Task<Candle?> GetLatestCandleAsync(string symbolCode, TimeFrame timeframe);

    Task AddCandlesAsync(IEnumerable<Candle> candles);

    Task<bool> HasCandleAsync(string symbolCode, TimeFrame timeframe, DateTime timestamp);
}