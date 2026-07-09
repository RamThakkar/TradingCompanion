using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

/// <summary>
/// Repository for IndiaVIX entity operations
/// </summary>
public class VIXRepository : GenericRepository<IndiaVIX>, IVIXRepository
{
    // ✅ REMOVED: private readonly ApplicationDbContext _context;

    public VIXRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<IndiaVIX?> GetByDateAsync(DateTime date)
    {
        return await _context.IndiaVIX
            .FirstOrDefaultAsync(v => v.Date == date.Date);
    }

    public async Task<IReadOnlyList<IndiaVIX>> GetRangeAsync(DateTime startDate, DateTime endDate)
    {
        return await _context.IndiaVIX
            .Where(v => v.Date >= startDate.Date && v.Date <= endDate.Date)
            .OrderBy(v => v.Date)
            .ToListAsync();
    }

    public async Task<IndiaVIX?> GetLatestAsync()
    {
        return await _context.IndiaVIX
            .OrderByDescending(v => v.Date)
            .FirstOrDefaultAsync();
    }

    public async Task<decimal?> GetVIXValueAsync(DateTime date)
    {
        var vix = await GetByDateAsync(date);
        return vix?.Close;
    }
}