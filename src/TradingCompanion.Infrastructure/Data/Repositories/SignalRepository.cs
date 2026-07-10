using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

public class SignalRepository : GenericRepository<Signal>, ISignalRepository
{
    private readonly ApplicationDbContext _context;

    public SignalRepository(ApplicationDbContext context) : base(context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<Signal>> GetSignalsForSymbolAsync(
        string symbolCode,
        DateTime startDate,
        DateTime endDate)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<Signal>();

        return await _context.Signals
            .Where(s => s.SymbolId == symbol.Id && s.GeneratedAt >= startDate && s.GeneratedAt <= endDate)
            .OrderByDescending(s => s.GeneratedAt)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<Signal>> GetActiveSignalsAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<Signal>();

        var now = DateTime.UtcNow;
        return await _context.Signals
            .Where(s => s.SymbolId == symbol.Id
                        && !s.IsTaken
                        && s.ExpiresAt > now
                        && s.SignalType != SignalType.NoTrade)
            .OrderByDescending(s => s.ProbabilityScore)
            .ToListAsync();
    }

    public async Task<Signal?> GetLatestSignalAsync(string symbolCode)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return null;

        return await _context.Signals
            .Where(s => s.SymbolId == symbol.Id)
            .OrderByDescending(s => s.GeneratedAt)
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<Signal>> GetSignalsBySetupAsync(
        string symbolCode,
        SetupType setup,
        DateTime startDate,
        DateTime endDate)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<Signal>();

        return await _context.Signals
            .Where(s => s.SymbolId == symbol.Id
                        && s.Setup == setup
                        && s.GeneratedAt >= startDate
                        && s.GeneratedAt <= endDate)
            .OrderByDescending(s => s.GeneratedAt)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<Signal>> GetSignalsWithHighProbabilityAsync(
        string symbolCode,
        decimal threshold = 70)
    {
        var symbol = await _context.Symbols.FirstOrDefaultAsync(s => s.Code == symbolCode);
        if (symbol == null) return new List<Signal>();

        return await _context.Signals
            .Where(s => s.SymbolId == symbol.Id
                        && s.ProbabilityScore >= threshold
                        && !s.IsTaken
                        && s.ExpiresAt > DateTime.UtcNow)
            .OrderByDescending(s => s.ProbabilityScore)
            .ToListAsync();
    }

    public async Task MarkSignalAsTakenAsync(long signalId)
    {
        var signal = await GetByIdAsync(signalId);
        if (signal != null)
        {
            signal.IsTaken = true;
            Update(signal);
        }
    }

    public async Task MarkSignalAsConfirmedAsync(long signalId)
    {
        var signal = await GetByIdAsync(signalId);
        if (signal != null)
        {
            signal.IsConfirmed = true;
            signal.ConfirmedAt = DateTime.UtcNow;
            Update(signal);
        }
    }

    public async Task<IReadOnlyList<Signal>> GetSignalsWithResultsAsync(DateTime startDate, DateTime endDate)
    {
        return await _context.Signals
            .Include(s => s.Symbol)
            .Where(s => s.GeneratedAt >= startDate && s.GeneratedAt <= endDate)
            .OrderByDescending(s => s.GeneratedAt)
            .ToListAsync();
    }
}