using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

public class CandleRepository : GenericRepository<Candle>, ICandleRepository
{
    private readonly ApplicationDbContext _context;

    public CandleRepository(ApplicationDbContext context) : base(context)
    {
        _context = context;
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
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return false;

        return await _context.Candles
            .AnyAsync(c => c.SymbolId == symbol.Id
                          && c.TimeFrame == timeframe
                          && c.Timestamp == timestamp);
    }
}