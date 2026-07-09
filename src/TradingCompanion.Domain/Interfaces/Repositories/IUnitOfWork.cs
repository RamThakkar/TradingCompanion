using TradingCompanion.Domain.Interfaces.Repositories;

namespace TradingCompanion.Domain.Interfaces;

public interface IUnitOfWork : IDisposable
{
    // ===== REPOSITORIES =====
    IRepository<T> Repository<T>() where T : class;
    ICandleRepository CandleRepository { get; }
    IDailyDataRepository DailyDataRepository { get; }
    ISignalRepository SignalRepository { get; }
    ITradeJournalRepository TradeJournalRepository { get; }
    IVIXRepository VIXRepository { get; }
    IRegimeRepository RegimeRepository { get; }
    IPerformanceRepository PerformanceRepository { get; }
    ISymbolRepository SymbolRepository { get; }  // ✅ ADD THIS

    // ===== TRANSACTIONS =====
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task CommitTransactionAsync(CancellationToken cancellationToken = default);
    Task RollbackTransactionAsync(CancellationToken cancellationToken = default);
    bool HasActiveTransaction { get; }
}
