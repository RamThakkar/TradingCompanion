using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

public class SymbolRepository : GenericRepository<Symbol>, ISymbolRepository
{
    public SymbolRepository(ApplicationDbContext context) : base(context)
    {
    }

    public async Task<Symbol?> GetByCodeAsync(string code)
    {
        return await _context.Symbols.FirstOrDefaultAsync(s => s.Code == code);
    }

    public async Task<IReadOnlyList<Symbol>> GetActiveSymbolsAsync()
    {
        return await _context.Symbols.Where(s => s.IsActive).ToListAsync();
    }
}
