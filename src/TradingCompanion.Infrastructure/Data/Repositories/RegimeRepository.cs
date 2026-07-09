using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

/// <summary>
/// Repository for RegimeLog entity operations
/// </summary>
public class RegimeRepository : GenericRepository<RegimeLog>, IRegimeRepository
{
    // ✅ REMOVED: private readonly ApplicationDbContext _context;

    public RegimeRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<RegimeLog?> GetCurrentRegimeAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.RegimeLogs
            .Where(r => r.SymbolId == symbol.Id && r.IsActive)
            .OrderByDescending(r => r.RegimeDate)
            .FirstOrDefaultAsync();
    }

    public async Task<RegimeLog?> GetRegimeForDateAsync(string symbolCode, DateTime date)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.RegimeLogs
            .FirstOrDefaultAsync(r => r.SymbolId == symbol.Id && r.RegimeDate == date.Date);
    }

    public async Task<IReadOnlyList<RegimeLog>> GetRegimeHistoryAsync(string symbolCode, int count)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<RegimeLog>();

        return await _context.RegimeLogs
            .Where(r => r.SymbolId == symbol.Id)
            .OrderByDescending(r => r.RegimeDate)
            .Take(count)
            .ToListAsync();
    }

    public async Task<MarketRegime?> GetRegimeValueAsync(string symbolCode, DateTime date)
    {
        var regime = await GetRegimeForDateAsync(symbolCode, date);
        return regime?.Regime;
    }
}