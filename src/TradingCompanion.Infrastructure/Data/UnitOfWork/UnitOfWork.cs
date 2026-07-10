using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;
using TradingCompanion.Infrastructure.Data.Repositories;

namespace TradingCompanion.Infrastructure.Data.UnitOfWork;

/// <summary>
/// Unit of Work implementation — wraps the EF Core DbContext and provides
/// repository access with shared change tracking and transaction support.
/// Registered as Scoped (one per request/job).
/// </summary>
public sealed class UnitOfWork : IUnitOfWork
{
    private readonly ApplicationDbContext _context;
    private readonly Dictionary<Type, object> _genericRepositories = new();
    private IDbContextTransaction? _transaction;
    private bool _disposed;

    public UnitOfWork(ApplicationDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    // ===== GENERIC REPOSITORY =====

    public IRepository<T> Repository<T>() where T : class
    {
        var type = typeof(T);
        if (!_genericRepositories.TryGetValue(type, out var repo))
        {
            repo = new GenericRepository<T>(_context);
            _genericRepositories[type] = repo;
        }
        return (IRepository<T>)repo;
    }

    // ===== TYPED REPOSITORIES (lazy-initialized) =====

    private ICandleRepository? _candleRepository;
    public ICandleRepository CandleRepository =>
        _candleRepository ??= new CandleRepository(_context);

    private IDailyDataRepository? _dailyDataRepository;
    public IDailyDataRepository DailyDataRepository =>
        _dailyDataRepository ??= new DailyDataRepository(_context);

    private ISignalRepository? _signalRepository;
    public ISignalRepository SignalRepository =>
        _signalRepository ??= new SignalRepository(_context);

    private ITradeJournalRepository? _tradeJournalRepository;
    public ITradeJournalRepository TradeJournalRepository =>
        _tradeJournalRepository ??= new TradeJournalRepository(_context);

    private IVIXRepository? _vixRepository;
    public IVIXRepository VIXRepository =>
        _vixRepository ??= new VIXRepository(_context);

    private IRegimeRepository? _regimeRepository;
    public IRegimeRepository RegimeRepository =>
        _regimeRepository ??= new RegimeRepository(_context);

    private IPerformanceRepository? _performanceRepository;
    public IPerformanceRepository PerformanceRepository =>
        _performanceRepository ??= new PerformanceRepository(_context);

    private ISymbolRepository? _symbolRepository;
    public ISymbolRepository SymbolRepository =>
        _symbolRepository ??= new SymbolRepository(_context);

    private IPreMoveAlertRepository? _preMoveAlertRepository;
    public IPreMoveAlertRepository PreMoveAlertRepository =>
        _preMoveAlertRepository ??= new PreMoveAlertRepository(_context);

    // ===== PERSISTENCE =====

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => await _context.SaveChangesAsync(cancellationToken);

    // ===== TRANSACTIONS =====

    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction != null)
            throw new InvalidOperationException("A transaction is already active. Commit or rollback before starting a new one.");

        _transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
    }

    public async Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction == null)
            throw new InvalidOperationException("No active transaction to commit.");

        await _transaction.CommitAsync(cancellationToken);
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    public async Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction == null) return; // Safe to call even without active transaction

        await _transaction.RollbackAsync(cancellationToken);
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    public bool HasActiveTransaction => _transaction != null;

    // ===== DISPOSAL =====

    public void Dispose()
    {
        if (_disposed) return;
        _transaction?.Dispose();
        _context.Dispose();
        _disposed = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        if (_transaction != null) await _transaction.DisposeAsync();
        await _context.DisposeAsync();
        _disposed = true;
    }
}
