using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;
using TradingCompanion.Infrastructure.Data.Repositories;

namespace TradingCompanion.Infrastructure.Data.UnitOfWork;

public class UnitOfWork : IUnitOfWork
{
    private readonly ApplicationDbContext _context;
    private readonly Dictionary<Type, object> _repositories = new();
    private IDbContextTransaction? _transaction;
    private bool _disposed;

    public UnitOfWork(ApplicationDbContext context)
    {
        _context = context;
    }

    public IRepository<T> Repository<T>() where T : class
    {
        var type = typeof(T);
        if (!_repositories.ContainsKey(type))
        {
            _repositories[type] = new GenericRepository<T>(_context);
        }
        return (IRepository<T>)_repositories[type];
    }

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

    // ✅ ADD THIS - SymbolRepository
    private ISymbolRepository? _symbolRepository;
    public ISymbolRepository SymbolRepository =>
        _symbolRepository ??= new SymbolRepository(_context);

    // ===== TRANSACTIONS =====
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => await _context.SaveChangesAsync(cancellationToken);

    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        _transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
    }

    public async Task CommitTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction != null)
        {
            await _transaction.CommitAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public async Task RollbackTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction != null)
        {
            await _transaction.RollbackAsync(cancellationToken);
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public bool HasActiveTransaction => _transaction != null;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                _transaction?.Dispose();
                _context.Dispose();
            }
            _disposed = true;
        }
    }
}
