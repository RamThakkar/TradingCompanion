using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

public class TradeJournalRepository : GenericRepository<TradeJournal>, ITradeJournalRepository
{
    private readonly ApplicationDbContext _context;

    public TradeJournalRepository(ApplicationDbContext context) : base(context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<TradeJournal>> GetTradesForSymbolAsync(
        string symbolCode,
        DateTime startDate,
        DateTime endDate)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<TradeJournal>();

        return await _context.TradeJournals
            .Where(t => t.SymbolId == symbol.Id && t.EntryTime >= startDate && t.EntryTime <= endDate)
            .OrderByDescending(t => t.EntryTime)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<TradeJournal>> GetOpenTradesAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<TradeJournal>();

        return await _context.TradeJournals
            .Where(t => t.SymbolId == symbol.Id && t.Status == TradeStatus.Open)
            .OrderByDescending(t => t.EntryTime)
            .ToListAsync();
    }

    public async Task<TradeJournal?> GetActiveTradeAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.TradeJournals
            .FirstOrDefaultAsync(t => t.SymbolId == symbol.Id && t.Status == TradeStatus.Open);
    }

    public async Task<TradeJournal?> GetAnyOpenTradeAsync()
    {
        return await _context.TradeJournals
            .Include(t => t.Symbol)
            .Where(t => t.Status == TradeStatus.Open)
            .OrderByDescending(t => t.EntryTime)
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<TradeJournal>> GetTradesByStatusAsync(
        string symbolCode,
        TradeStatus status)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<TradeJournal>();

        return await _context.TradeJournals
            .Where(t => t.SymbolId == symbol.Id && t.Status == status)
            .OrderByDescending(t => t.EntryTime)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<TradeJournal>> GetDailyTradesAsync(
        string symbolCode,
        DateTime date)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<TradeJournal>();

        var startDate = date.Date;
        var endDate = startDate.AddDays(1);

        return await _context.TradeJournals
            .Where(t => t.SymbolId == symbol.Id && t.EntryTime >= startDate && t.EntryTime < endDate)
            .OrderByDescending(t => t.EntryTime)
            .ToListAsync();
    }

    public async Task UpdateTradeStatusAsync(long tradeId, TradeStatus status, decimal? exitPrice = null)
    {
        var trade = await GetByIdAsync(tradeId);
        if (trade != null)
        {
            trade.Status = status;
            if (exitPrice.HasValue)
            {
                trade.ExitPrice = exitPrice.Value;
                trade.ExitTime = DateTime.UtcNow;
                trade.ProfitPoints = exitPrice.Value - trade.EntryPrice;
                if (trade.Direction == "Short")
                {
                    trade.ProfitPoints = trade.EntryPrice - exitPrice.Value;
                }
            }
            Update(trade);
        }
    }
}