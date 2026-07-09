namespace TradingCompanion.BuildingBlocks.Extensions;

/// <summary>
/// IEnumerable extension methods.
/// </summary>
public static class EnumerableExtensions
{
    /// <summary>Process items in batches of a given size.</summary>
    public static IEnumerable<IReadOnlyList<T>> Batch<T>(this IEnumerable<T> source, int batchSize)
    {
        var batch = new List<T>(batchSize);
        foreach (var item in source)
        {
            batch.Add(item);
            if (batch.Count == batchSize)
            {
                yield return batch.AsReadOnly();
                batch = new List<T>(batchSize);
            }
        }
        if (batch.Count > 0)
            yield return batch.AsReadOnly();
    }

    /// <summary>Check if collection is null or empty.</summary>
    public static bool IsNullOrEmpty<T>(this IEnumerable<T>? source)
        => source == null || !source.Any();

    /// <summary>Safe ForEach on IEnumerable (not just List).</summary>
    public static void ForEach<T>(this IEnumerable<T> source, Action<T> action)
    {
        foreach (var item in source)
            action(item);
    }
}
