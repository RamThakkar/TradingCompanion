using System.Linq.Expressions;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Base class for creating specifications. Inherit from this to build type-safe queries.
/// 
/// Usage:
///   public class ActiveSignalsSpec : BaseSpecification&lt;Signal&gt;
///   {
///       public ActiveSignalsSpec(long symbolId) 
///           : base(s => s.SymbolId == symbolId && !s.IsTaken && s.ExpiresAt > DateTime.UtcNow)
///       {
///           AddOrderByDescending(s => s.ProbabilityScore);
///           ApplyPaging(0, 10);
///       }
///   }
///   
///   // Then use it:
///   var signals = await _unitOfWork.Repository&lt;Signal&gt;().FindAsync(new ActiveSignalsSpec(symbolId));
/// </summary>
/// <typeparam name="T">Entity type</typeparam>
public abstract class BaseSpecification<T> : ISpecification<T> where T : class
{
    public Expression<Func<T, bool>>? Criteria { get; }
    public List<Expression<Func<T, object>>> Includes { get; } = new();
    public List<string> IncludeStrings { get; } = new();
    public Expression<Func<T, object>>? OrderBy { get; private set; }
    public Expression<Func<T, object>>? OrderByDescending { get; private set; }
    public Expression<Func<T, object>>? ThenBy { get; private set; }
    public Expression<Func<T, object>>? ThenByDescending { get; private set; }
    public int? Take { get; private set; }
    public int? Skip { get; private set; }
    public bool IsPagingEnabled { get; private set; }
    public bool AsNoTracking { get; private set; }

    /// <summary>
    /// Create a specification with no filter (returns all).
    /// </summary>
    protected BaseSpecification()
    {
    }

    /// <summary>
    /// Create a specification with a where clause.
    /// </summary>
    protected BaseSpecification(Expression<Func<T, bool>> criteria)
    {
        Criteria = criteria;
    }

    /// <summary>Add an eager-load include (strongly typed).</summary>
    protected void AddInclude(Expression<Func<T, object>> includeExpression)
        => Includes.Add(includeExpression);

    /// <summary>Add an eager-load include (string path for nested includes like "Symbol.Candles").</summary>
    protected void AddInclude(string includeString)
        => IncludeStrings.Add(includeString);

    /// <summary>Set ascending order.</summary>
    protected void AddOrderBy(Expression<Func<T, object>> orderByExpression)
        => OrderBy = orderByExpression;

    /// <summary>Set descending order.</summary>
    protected void AddOrderByDescending(Expression<Func<T, object>> orderByDescExpression)
        => OrderByDescending = orderByDescExpression;

    /// <summary>Set secondary ascending order.</summary>
    protected void AddThenBy(Expression<Func<T, object>> thenByExpression)
        => ThenBy = thenByExpression;

    /// <summary>Set secondary descending order.</summary>
    protected void AddThenByDescending(Expression<Func<T, object>> thenByDescExpression)
        => ThenByDescending = thenByDescExpression;

    /// <summary>Apply paging (skip/take).</summary>
    protected void ApplyPaging(int skip, int take)
    {
        Skip = skip;
        Take = take;
        IsPagingEnabled = true;
    }

    /// <summary>Mark as read-only (no EF tracking overhead).</summary>
    protected void ApplyAsNoTracking()
        => AsNoTracking = true;
}
