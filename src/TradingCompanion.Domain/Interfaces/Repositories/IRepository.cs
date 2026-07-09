namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Generic repository interface providing CRUD operations and Specification pattern queries.
/// All domain repositories extend this with entity-specific methods.
/// </summary>
/// <typeparam name="T">Entity type</typeparam>
public interface IRepository<T> where T : class
{
    // ===== READ =====
    Task<T?> GetByIdAsync(long id);
    Task<IReadOnlyList<T>> GetAllAsync();

    // ===== SPECIFICATION QUERIES =====
    Task<IReadOnlyList<T>> FindAsync(ISpecification<T> spec);
    Task<T?> FindOneAsync(ISpecification<T> spec);
    Task<int> CountAsync(ISpecification<T> spec);
    Task<bool> ExistsAsync(ISpecification<T> spec);

    // ===== WRITE =====
    Task<T> AddAsync(T entity);
    Task<IEnumerable<T>> AddRangeAsync(IEnumerable<T> entities);
    void Update(T entity);
    void Delete(T entity);
    void DeleteRange(IEnumerable<T> entities);
}
