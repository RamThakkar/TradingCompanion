using Microsoft.EntityFrameworkCore;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Infrastructure.Data.Context;

namespace TradingCompanion.Infrastructure.Data.Repositories;

/// <summary>
/// Generic repository implementation using the Specification pattern.
/// Provides CRUD operations for any entity type.
/// </summary>
/// <typeparam name="T">Entity type</typeparam>
public class GenericRepository<T> : IRepository<T> where T : class
{
    protected readonly ApplicationDbContext _context;
    protected readonly DbSet<T> _dbSet;

    public GenericRepository(ApplicationDbContext context)
    {
        _context = context;
        _dbSet = context.Set<T>();
    }

    public virtual async Task<T?> GetByIdAsync(long id)
        => await _dbSet.FindAsync(id);

    public virtual async Task<IReadOnlyList<T>> GetAllAsync()
        => await _dbSet.AsNoTracking().ToListAsync();

    public virtual async Task<IReadOnlyList<T>> FindAsync(ISpecification<T> spec)
        => await SpecificationEvaluator<T>.GetQuery(_dbSet.AsQueryable(), spec).ToListAsync();

    public virtual async Task<T?> FindOneAsync(ISpecification<T> spec)
        => await SpecificationEvaluator<T>.GetQuery(_dbSet.AsQueryable(), spec).FirstOrDefaultAsync();

    public virtual async Task<int> CountAsync(ISpecification<T> spec)
        => await SpecificationEvaluator<T>.GetQuery(_dbSet.AsQueryable(), spec).CountAsync();

    public virtual async Task<bool> ExistsAsync(ISpecification<T> spec)
        => await SpecificationEvaluator<T>.GetQuery(_dbSet.AsQueryable(), spec).AnyAsync();

    public virtual async Task<T> AddAsync(T entity)
    {
        await _dbSet.AddAsync(entity);
        return entity;
    }

    public virtual async Task<IEnumerable<T>> AddRangeAsync(IEnumerable<T> entities)
    {
        var list = entities.ToList();
        await _dbSet.AddRangeAsync(list);
        return list;
    }

    public virtual void Update(T entity)
        => _dbSet.Update(entity);

    public virtual void Delete(T entity)
        => _dbSet.Remove(entity);

    public virtual void DeleteRange(IEnumerable<T> entities)
        => _dbSet.RemoveRange(entities);
}

/// <summary>
/// Translates an ISpecification into an EF Core IQueryable.
/// Handles: Criteria, Includes, Ordering, Paging, AsNoTracking.
/// </summary>
public static class SpecificationEvaluator<T> where T : class
{
    public static IQueryable<T> GetQuery(IQueryable<T> inputQuery, ISpecification<T> spec)
    {
        var query = inputQuery;

        // AsNoTracking for read-only queries
        if (spec.AsNoTracking)
        {
            query = query.AsNoTracking();
        }

        // Where clause
        if (spec.Criteria != null)
        {
            query = query.Where(spec.Criteria);
        }

        // Strongly-typed includes
        query = spec.Includes.Aggregate(query, (current, include) => current.Include(include));

        // String-based includes (for nested paths like "Symbol.Candles")
        query = spec.IncludeStrings.Aggregate(query, (current, include) => current.Include(include));

        // Primary ordering
        if (spec.OrderBy != null)
        {
            var ordered = query.OrderBy(spec.OrderBy);

            // Secondary ordering
            if (spec.ThenBy != null)
                ordered = ordered.ThenBy(spec.ThenBy);
            else if (spec.ThenByDescending != null)
                ordered = ordered.ThenByDescending(spec.ThenByDescending);

            query = ordered;
        }
        else if (spec.OrderByDescending != null)
        {
            var ordered = query.OrderByDescending(spec.OrderByDescending);

            if (spec.ThenBy != null)
                ordered = ordered.ThenBy(spec.ThenBy);
            else if (spec.ThenByDescending != null)
                ordered = ordered.ThenByDescending(spec.ThenByDescending);

            query = ordered;
        }

        // Paging
        if (spec.IsPagingEnabled)
        {
            query = query.Skip(spec.Skip ?? 0).Take(spec.Take ?? 20);
        }

        return query;
    }
}
