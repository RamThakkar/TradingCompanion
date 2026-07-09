using System.Linq.Expressions;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Specification pattern interface for building type-safe, composable query criteria.
/// Use with IRepository.FindAsync(spec) to query entities without leaking EF Core details.
/// </summary>
/// <typeparam name="T">Entity type</typeparam>
public interface ISpecification<T> where T : class
{
    /// <summary>Where clause expression.</summary>
    Expression<Func<T, bool>>? Criteria { get; }

    /// <summary>Eager-load related entities (strongly typed).</summary>
    List<Expression<Func<T, object>>> Includes { get; }

    /// <summary>Eager-load related entities (string path for nested includes).</summary>
    List<string> IncludeStrings { get; }

    /// <summary>Order by ascending.</summary>
    Expression<Func<T, object>>? OrderBy { get; }

    /// <summary>Order by descending.</summary>
    Expression<Func<T, object>>? OrderByDescending { get; }

    /// <summary>Then-by for secondary ordering.</summary>
    Expression<Func<T, object>>? ThenBy { get; }

    /// <summary>Then-by descending for secondary ordering.</summary>
    Expression<Func<T, object>>? ThenByDescending { get; }

    /// <summary>Max records to take.</summary>
    int? Take { get; }

    /// <summary>Records to skip.</summary>
    int? Skip { get; }

    /// <summary>Whether paging is enabled (Take/Skip will be applied).</summary>
    bool IsPagingEnabled { get; }

    /// <summary>Whether to use AsNoTracking for read-only queries.</summary>
    bool AsNoTracking { get; }
}
