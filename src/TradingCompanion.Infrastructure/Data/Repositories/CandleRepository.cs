using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

public class CandleRepository : GenericRepository<Candle>, ICandleRepository
{
    public CandleRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<IReadOnlyList<Candle>> GetCandlesAsync(
        string symbolCode,
        TimeFrame timeframe,
        DateTime startDate,
        DateTime endDate)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<Candle>();

        return await _context.Candles
            .Where(c => c.SymbolId == symbol.Id
                        && c.TimeFrame == timeframe
                        && c.Timestamp >= startDate
                        && c.Timestamp <= endDate)
            .OrderBy(c => c.Timestamp)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<Candle>> GetLatestCandlesAsync(
        string symbolCode,
        TimeFrame timeframe,
        int count)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<Candle>();

        return await _context.Candles
            .Where(c => c.SymbolId == symbol.Id && c.TimeFrame == timeframe)
            .OrderByDescending(c => c.Timestamp)
            .Take(count)
            .OrderBy(c => c.Timestamp)
            .ToListAsync();
    }

    public async Task<Candle?> GetLatestCandleAsync(string symbolCode, TimeFrame timeframe)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.Candles
            .Where(c => c.SymbolId == symbol.Id && c.TimeFrame == timeframe)
            .OrderByDescending(c => c.Timestamp)
            .FirstOrDefaultAsync();
    }

    public async Task AddCandlesAsync(IEnumerable<Candle> candles)
    {
        await _context.Candles.AddRangeAsync(candles);
    }

    public async Task<bool> HasCandleAsync(string symbolCode, TimeFrame timeframe, DateTime timestamp)
    {
        // Single query with join (no separate symbol lookup)
        return await _context.Candles
            .AnyAsync(c => c.Symbol.Code == symbolCode
                          && c.TimeFrame == timeframe
                          && c.Timestamp == timestamp);
    }

    /// <summary>
    /// Fast duplicate check using symbolId directly — no symbol table lookup needed.
    /// Use from WebSocket handler and backfill job where symbolId is already known.
    /// </summary>
    public async Task<bool> HasCandleByIdAsync(long symbolId, TimeFrame timeframe, DateTime timestamp)
    {
        return await _context.Candles
            .AnyAsync(c => c.SymbolId == symbolId
                          && c.TimeFrame == timeframe
                          && c.Timestamp == timestamp);
    }

    /// <summary>
    /// Batch check — returns all timestamps that already exist in a date range.
    /// Replaces N individual HasCandleAsync calls with ONE query during backfill.
    /// </summary>
    public async Task<HashSet<DateTime>> GetExistingTimestampsAsync(
        long symbolId, TimeFrame timeframe, DateTime from, DateTime to)
    {
        var timestamps = await _context.Candles
            .Where(c => c.SymbolId == symbolId
                       && c.TimeFrame == timeframe
                       && c.Timestamp >= from
                       && c.Timestamp <= to)
            .Select(c => c.Timestamp)
            .ToListAsync();

        return new HashSet<DateTime>(timestamps);
    }

    /// <summary>
    /// Update the Volume field on an existing candle matching symbolId + timeframe + timestamp.
    /// Used by futures volume backfill to add real volume data to spot candles.
    /// </summary>
    public async Task<bool> UpdateVolumeAsync(long symbolId, TimeFrame timeFrame, DateTime timestamp, decimal volume)
    {
        var candle = await _context.Candles
            .FirstOrDefaultAsync(c => c.SymbolId == symbolId
                                   && c.TimeFrame == timeFrame
                                   && c.Timestamp == timestamp);

        if (candle == null) return false;

        candle.Volume = volume;
        return true;
    }
}