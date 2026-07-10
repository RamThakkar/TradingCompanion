using TradingCompanion.Domain.Interfaces.Repositories;

namespace TradingCompanion.Domain.Interfaces;

/// <summary>
/// Unit of Work pattern — coordinates writes across multiple repositories in a single transaction.
/// Registered as Scoped in DI. One instance per HTTP request / Hangfire job scope.
/// </summary>
public interface IUnitOfWork : IDisposable, IAsyncDisposable
{
    // ===== GENERIC REPOSITORY ACCESS =====

    /// <summary>Get a generic repository for any entity type.</summary>
    IRepository<T> Repository<T>() where T : class;

    // ===== TYPED REPOSITORIES (domain-specific query methods) =====

    ICandleRepository CandleRepository { get; }
    IDailyDataRepository DailyDataRepository { get; }
    ISignalRepository SignalRepository { get; }
    ITradeJournalRepository TradeJournalRepository { get; }
    IVIXRepository VIXRepository { get; }
    IRegimeRepository RegimeRepository { get; }
    IPerformanceRepository PerformanceRepository { get; }
    ISymbolRepository SymbolRepository { get; }
    IPreMoveAlertRepository PreMoveAlertRepository { get; }

    // ===== PERSISTENCE =====

    /// <summary>Persist all tracked changes to the database.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    // ===== TRANSACTIONS =====

    /// <summary>Begin an explicit database transaction.</summary>
    Task BeginTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Commit the active transaction.</summary>
    Task CommitTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Rollback the active transaction.</summary>
    Task RollbackTransactionAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether a transaction is currently active.</summary>
    bool HasActiveTransaction { get; }
}
