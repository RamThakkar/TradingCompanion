using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

public class PreMoveAlertRepository : GenericRepository<PreMoveAlertRecord>, IPreMoveAlertRepository
{
    public PreMoveAlertRepository(ApplicationDbContext context) : base(context) { }

    public async Task<List<PreMoveAlertRecord>> GetPendingAlertsAsync(string symbol)
    {
        return await _context.Set<PreMoveAlertRecord>()
            .Where(a => a.Symbol == symbol && a.IsWin == null)
            .OrderBy(a => a.AlertTime)
            .ToListAsync();
    }

    public async Task<List<PreMoveAlertRecord>> GetVerifiedAlertsAsync(string symbol, int daysBack = 30)
    {
        var startDate = DateTime.UtcNow.AddDays(-daysBack);
        return await _context.Set<PreMoveAlertRecord>()
            .Where(a => a.Symbol == symbol && a.IsWin != null && a.AlertTime >= startDate)
            .OrderByDescending(a => a.AlertTime)
            .ToListAsync();
    }

    public async Task<List<PreMoveAlertRecord>> GetAllAlertsAsync(string symbol, DateTime from, DateTime to)
    {
        return await _context.Set<PreMoveAlertRecord>()
            .Where(a => a.Symbol == symbol && a.AlertTime >= from && a.AlertTime <= to)
            .OrderByDescending(a => a.AlertTime)
            .ToListAsync();
    }
}
