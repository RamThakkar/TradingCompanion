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

    /// <summary>
    /// Fast duplicate check using symbolId directly (avoids N+1 symbol lookup).
    /// Use this when you already have the symbolId (e.g., from WebSocket handler or backfill).
    /// </summary>
    Task<bool> HasCandleByIdAsync(long symbolId, TimeFrame timeframe, DateTime timestamp);

    /// <summary>
    /// Batch duplicate check — returns set of timestamps that already exist.
    /// Much faster than calling HasCandleAsync per candle during backfill.
    /// </summary>
    Task<HashSet<DateTime>> GetExistingTimestampsAsync(long symbolId, TimeFrame timeframe, DateTime from, DateTime to);

    /// <summary>
    /// Update the Volume field on an existing candle (used for futures volume backfill).
    /// Returns true if a matching candle was found and updated.
    /// </summary>
    Task<bool> UpdateVolumeAsync(long symbolId, TimeFrame timeFrame, DateTime timestamp, decimal volume);
}
