using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

/// <summary>
/// Repository for PerformanceDaily entity operations
/// </summary>
public class PerformanceRepository : GenericRepository<PerformanceDaily>, IPerformanceRepository
{
    // ✅ FIXED: Removed the duplicate _context declaration.
    // We will use 'base._context' or '_context' from the base class.

    public PerformanceRepository(ApplicationDbContext context) : base(context)
    {
        // The base class already has _context, no need to redeclare.
    }

    public async Task<PerformanceDaily?> GetByDateAsync(string symbolCode, DateTime date)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.PerformanceDaily
            .FirstOrDefaultAsync(p => p.SymbolId == symbol.Id && p.TradeDate == date.Date);
    }

    public async Task<IReadOnlyList<PerformanceDaily>> GetRangeAsync(string symbolCode, DateTime startDate, DateTime endDate)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<PerformanceDaily>();

        return await _context.PerformanceDaily
            .Where(p => p.SymbolId == symbol.Id && p.TradeDate >= startDate.Date && p.TradeDate <= endDate.Date)
            .OrderBy(p => p.TradeDate)
            .ToListAsync();
    }

    public async Task<PerformanceDaily?> GetLatestAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.PerformanceDaily
            .Where(p => p.SymbolId == symbol.Id)
            .OrderByDescending(p => p.TradeDate)
            .FirstOrDefaultAsync();
    }

    // ===== SETUP ACCURACY METHODS =====
    public async Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths)
    {
        return await _context.SetupAccuracies
            .FirstOrDefaultAsync(s => s.SetupType == setupType && s.WindowMonths == windowMonths);
    }

    public async Task UpdateSetupAccuracyAsync(SetupAccuracy accuracy)
    {
        var existing = await GetSetupAccuracyAsync(accuracy.SetupType, accuracy.WindowMonths);
        if (existing != null)
        {
            existing.TotalSignals = accuracy.TotalSignals;
            existing.SuccessfulTrades = accuracy.SuccessfulTrades;
            existing.WinRate = accuracy.WinRate;
            existing.AvgRiskReward = accuracy.AvgRiskReward;
            existing.CalculatedAt = DateTime.UtcNow;

            _context.SetupAccuracies.Update(existing);
        }
        else
        {
            await _context.SetupAccuracies.AddAsync(accuracy);
        }
    }

    // ===== PERFORMANCE DAILY METHODS =====
    public async Task AddPerformanceDailyAsync(PerformanceDaily performance)
    {
        await _context.PerformanceDaily.AddAsync(performance);
    }

    public async Task UpdatePerformanceDailyAsync(PerformanceDaily performance)
    {
        var existing = await GetByDateAsync(
            (await _context.Symbols.FindAsync(performance.SymbolId))?.Code ?? string.Empty,
            performance.TradeDate);

        if (existing != null)
        {
            existing.TotalTrades = performance.TotalTrades;
            existing.WinningTrades = performance.WinningTrades;
            existing.LosingTrades = performance.LosingTrades;
            existing.TotalProfitPoints = performance.TotalProfitPoints;
            existing.TotalLossPoints = performance.TotalLossPoints;
            existing.NetProfitPoints = performance.NetProfitPoints;
            existing.WinRate = performance.WinRate;
            existing.AvgRiskReward = performance.AvgRiskReward;
            _context.PerformanceDaily.Update(existing);
        }
        else
        {
            await _context.PerformanceDaily.AddAsync(performance);
        }
    }
}