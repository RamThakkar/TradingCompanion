using TradingCompanion.BuildingBlocks.Exceptions;

namespace TradingCompanion.BuildingBlocks.Guards;

/// <summary>
/// Guard clauses for defensive programming.
/// Throws domain-specific exceptions instead of generic ArgumentExceptions.
/// 
/// Usage:
///   Guard.Against.Null(entity, nameof(entity));
///   Guard.Against.NotFound(trade, "Trade", tradeId);
///   Guard.Against.Empty(symbolCode, nameof(symbolCode));
///   Guard.Against.NegativeOrZero(price, nameof(price));
/// </summary>
public static class Guard
{
    public static GuardClause Against => new();
}

public class GuardClause
{
    /// <summary>Throws if value is null.</summary>
    public T Null<T>(T? value, string paramName) where T : class
    {
        if (value is null)
            throw new ArgumentNullException(paramName, $"{paramName} cannot be null");
        return value;
    }

    /// <summary>Throws NotFoundException if entity is null (typical after DB lookup).</summary>
    public T NotFound<T>(T? value, string resourceName, object key) where T : class
    {
        if (value is null)
            throw new NotFoundException(resourceName, key);
        return value;
    }

    /// <summary>Throws if string is null or empty.</summary>
    public string Empty(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{paramName} cannot be null or empty", paramName);
        return value;
    }

    /// <summary>Throws if number is negative or zero.</summary>
    public decimal NegativeOrZero(decimal value, string paramName)
    {
        if (value <= 0)
            throw new ArgumentException($"{paramName} must be greater than zero", paramName);
        return value;
    }

    /// <summary>Throws if number is negative or zero.</summary>
    public int NegativeOrZero(int value, string paramName)
    {
        if (value <= 0)
            throw new ArgumentException($"{paramName} must be greater than zero", paramName);
        return value;
    }

    /// <summary>Throws if number is negative or zero.</summary>
    public long NegativeOrZero(long value, string paramName)
    {
        if (value <= 0)
            throw new ArgumentException($"{paramName} must be greater than zero", paramName);
        return value;
    }

    /// <summary>Throws BusinessValidationException if condition is false.</summary>
    public void BusinessRule(bool condition, string message)
    {
        if (!condition)
            throw new BusinessValidationException(message);
    }

    /// <summary>Throws ConflictException if condition is true.</summary>
    public void Conflict(bool condition, string message)
    {
        if (condition)
            throw new ConflictException(message);
    }
}
