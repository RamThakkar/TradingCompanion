using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

/// <summary>
/// Repository for DailyData entity operations
/// </summary>
public class DailyDataRepository : GenericRepository<DailyData>, IDailyDataRepository
{
    // ✅ REMOVED: private readonly ApplicationDbContext _context;
    // The base class already has _context, use it directly.

    public DailyDataRepository(ApplicationDbContext context) : base(context)
    {
        // No need to assign _context here, base class handles it.
    }

    public async Task<DailyData?> GetByDateAsync(string symbolCode, DateTime date)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.DailyData
            .FirstOrDefaultAsync(d => d.SymbolId == symbol.Id && d.Date == date.Date);
    }

    public async Task<IReadOnlyList<DailyData>> GetRangeAsync(string symbolCode, DateTime startDate, DateTime endDate)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<DailyData>();

        return await _context.DailyData
            .Where(d => d.SymbolId == symbol.Id && d.Date >= startDate.Date && d.Date <= endDate.Date)
            .OrderBy(d => d.Date)
            .ToListAsync();
    }

    public async Task<DailyData?> GetLatestAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.DailyData
            .Where(d => d.SymbolId == symbol.Id)
            .OrderByDescending(d => d.Date)
            .FirstOrDefaultAsync();
    }

    public async Task<decimal> GetEMA20Async(string symbolCode, DateTime date)
    {
        var daily = await GetByDateAsync(symbolCode, date);
        return daily?.EMA20 ?? 0;
    }

    public async Task<decimal> GetADXAsync(string symbolCode, DateTime date)
    {
        var daily = await GetByDateAsync(symbolCode, date);
        return daily?.ADX14 ?? 0;
    }

    public async Task<decimal> GetATRAsync(string symbolCode, DateTime date)
    {
        var daily = await GetByDateAsync(symbolCode, date);
        return daily?.ATR14 ?? 0;
    }
}