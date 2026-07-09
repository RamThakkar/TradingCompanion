using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Repositories;

public interface ISymbolRepository : IRepository<Symbol>
{
    Task<Symbol?> GetByCodeAsync(string code);
    Task<IReadOnlyList<Symbol>> GetActiveSymbolsAsync();
}
