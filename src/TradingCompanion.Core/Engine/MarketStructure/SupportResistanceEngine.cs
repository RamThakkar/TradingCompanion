using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Engine.MarketStructure;

/// <summary>
/// Finds dynamic Support and Resistance levels from historical price data.
/// 
/// Algorithm:
/// 1. Scan candle highs/lows for "pivot points" (local extremes)
/// 2. Cluster nearby pivot points into zones (within tolerance)
/// 3. Count how many times each zone was tested (touch count)
/// 4. Rank zones by: touch count × recency weight
/// 
/// A zone tested 4 times in the last week is MUCH stronger than one tested 2 times a month ago.
/// </summary>
public class SupportResistanceEngine
{
    /// <summary>
    /// Calculate dynamic S/R levels from candle data.
    /// </summary>
    /// <param name="candles">Historical candles (at least 50 recommended)</param>
    /// <param name="tolerancePercent">How close prices need to be to count as "same level" (0.2% default)</param>
    /// <param name="minTouches">Minimum touches to qualify as a valid S/R level</param>
    /// <returns>List of S/R levels sorted by strength (strongest first)</returns>
    public List<SRLevel> CalculateLevels(
        IReadOnlyList<Candle> candles,
        decimal tolerancePercent = 0.002m,
        int minTouches = 2)
    {
        if (candles.Count < 10) return new List<SRLevel>();

        var pivotPoints = FindPivotPoints(candles);
        var clustered = ClusterIntoPriceZones(pivotPoints, candles.Last().Close, tolerancePercent);
        var filtered = clustered.Where(z => z.TouchCount >= minTouches).ToList();

        // Sort by strength (touch count × recency)
        foreach (var level in filtered)
        {
            CalculateStrength(level, candles.Last().Timestamp);
        }

        return filtered.OrderByDescending(l => l.Strength).Take(10).ToList();
    }

    /// <summary>
    /// Check if a price is near any S/R level. Returns the nearest level or null.
    /// </summary>
    public SRLevel? GetNearestLevel(decimal price, List<SRLevel> levels, decimal tolerancePercent = 0.003m)
    {
        if (price <= 0 || !levels.Any()) return null;

        var tolerance = price * tolerancePercent;

        return levels
            .Where(l => Math.Abs(l.Price - price) <= tolerance)
            .OrderBy(l => Math.Abs(l.Price - price))
            .FirstOrDefault();
    }

    /// <summary>
    /// Find pivot points (local highs and lows) in the candle data.
    /// A pivot high: candle high > both neighbors' highs.
    /// A pivot low: candle low < both neighbors' lows.
    /// </summary>
    private List<PivotPoint> FindPivotPoints(IReadOnlyList<Candle> candles)
    {
        var pivots = new List<PivotPoint>();

        for (int i = 2; i < candles.Count - 2; i++)
        {
            var c = candles[i];
            var prev1 = candles[i - 1];
            var prev2 = candles[i - 2];
            var next1 = candles[i + 1];
            var next2 = candles[i + 2];

            // Pivot High (resistance): higher than 2 candles on each side
            if (c.High > prev1.High && c.High > prev2.High &&
                c.High > next1.High && c.High > next2.High)
            {
                pivots.Add(new PivotPoint
                {
                    Price = c.High,
                    Timestamp = c.Timestamp,
                    Type = SRType.Resistance
                });
            }

            // Pivot Low (support): lower than 2 candles on each side
            if (c.Low < prev1.Low && c.Low < prev2.Low &&
                c.Low < next1.Low && c.Low < next2.Low)
            {
                pivots.Add(new PivotPoint
                {
                    Price = c.Low,
                    Timestamp = c.Timestamp,
                    Type = SRType.Support
                });
            }
        }

        return pivots;
    }

    /// <summary>
    /// Cluster nearby pivot points into price zones.
    /// Pivots within tolerance % of each other are the "same level".
    /// </summary>
    private List<SRLevel> ClusterIntoPriceZones(List<PivotPoint> pivots, decimal currentPrice, decimal tolerancePercent)
    {
        var levels = new List<SRLevel>();
        var used = new HashSet<int>();

        for (int i = 0; i < pivots.Count; i++)
        {
            if (used.Contains(i)) continue;

            var cluster = new List<PivotPoint> { pivots[i] };
            used.Add(i);

            // Find all other pivots near this one
            for (int j = i + 1; j < pivots.Count; j++)
            {
                if (used.Contains(j)) continue;

                var distance = Math.Abs(pivots[i].Price - pivots[j].Price);
                var threshold = pivots[i].Price * tolerancePercent;

                if (distance <= threshold)
                {
                    cluster.Add(pivots[j]);
                    used.Add(j);
                }
            }

            // Create S/R level from cluster
            var avgPrice = cluster.Average(p => p.Price);
            var hasSupport = cluster.Any(p => p.Type == SRType.Support);
            var hasResistance = cluster.Any(p => p.Type == SRType.Resistance);

            var type = hasSupport && hasResistance ? SRType.Pivot
                : hasSupport ? SRType.Support
                : SRType.Resistance;

            levels.Add(new SRLevel
            {
                Price = Math.Round(avgPrice, 2),
                TouchCount = cluster.Count,
                FirstTouch = cluster.Min(p => p.Timestamp),
                LastTouch = cluster.Max(p => p.Timestamp),
                Type = type,
                IsAboveCurrentPrice = avgPrice > currentPrice
            });
        }

        return levels;
    }

    /// <summary>
    /// Calculate strength score: touch count × recency weight.
    /// Recent touches count more than old ones.
    /// </summary>
    private void CalculateStrength(SRLevel level, DateTime currentTime)
    {
        // Recency: levels touched recently are stronger
        var daysSinceLastTouch = (currentTime - level.LastTouch).TotalDays;
        var recencyWeight = daysSinceLastTouch < 1 ? 3.0m
            : daysSinceLastTouch < 3 ? 2.0m
            : daysSinceLastTouch < 7 ? 1.5m
            : daysSinceLastTouch < 14 ? 1.0m
            : 0.5m;

        level.Strength = (decimal)level.TouchCount * recencyWeight;
    }
}

/// <summary>
/// A Support or Resistance price level with metadata.
/// </summary>
public class SRLevel
{
    /// <summary>The price level.</summary>
    public decimal Price { get; set; }

    /// <summary>How many times this level was tested.</summary>
    public int TouchCount { get; set; }

    /// <summary>When this level was first identified.</summary>
    public DateTime FirstTouch { get; set; }

    /// <summary>Most recent time this level was tested.</summary>
    public DateTime LastTouch { get; set; }

    /// <summary>Support, Resistance, or Pivot (both).</summary>
    public SRType Type { get; set; }

    /// <summary>Is this level above or below current market price?</summary>
    public bool IsAboveCurrentPrice { get; set; }

    /// <summary>Strength score (higher = more reliable). Touch count × recency.</summary>
    public decimal Strength { get; set; }

    /// <summary>Human-readable description.</summary>
    public string Description => $"{Type} at {Price:F2} (tested {TouchCount}x, last: {LastTouch:MMM dd})";
}

/// <summary>Type of S/R level.</summary>
public enum SRType
{
    Support,
    Resistance,
    Pivot  // Acts as both support and resistance
}

/// <summary>Internal: a single pivot point found in the data.</summary>
internal class PivotPoint
{
    public decimal Price { get; set; }
    public DateTime Timestamp { get; set; }
    public SRType Type { get; set; }
}
