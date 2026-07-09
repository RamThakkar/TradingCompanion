namespace TradingCompanion.BuildingBlocks.Extensions;

/// <summary>
/// String extension methods for common operations.
/// </summary>
public static class StringExtensions
{
    /// <summary>Truncate string to max length with optional suffix.</summary>
    public static string Truncate(this string value, int maxLength, string suffix = "...")
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            return value;
        return value[..(maxLength - suffix.Length)] + suffix;
    }

    /// <summary>Convert to upper and trim (for symbol codes).</summary>
    public static string ToSymbolCode(this string value)
        => value?.Trim().ToUpperInvariant() ?? string.Empty;

    /// <summary>Check if string has value (not null/empty/whitespace).</summary>
    public static bool HasValue(this string? value)
        => !string.IsNullOrWhiteSpace(value);
}
