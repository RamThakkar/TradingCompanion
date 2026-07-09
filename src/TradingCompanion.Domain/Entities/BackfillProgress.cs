using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Tracks the progress of historical data backfill per symbol per timeframe.
/// Used to resume from where we left off if a backfill job is interrupted.
/// </summary>
public class BackfillProgress : BaseEntity
{
    public long SymbolId { get; set; }
    public Symbol Symbol { get; set; } = null!;

    public TimeFrame TimeFrame { get; set; }

    /// <summary>The earliest date we have data for (start of backfill range).</summary>
    public DateTime EarliestDate { get; set; }

    /// <summary>The latest date we have data for (resume point).</summary>
    public DateTime LatestDate { get; set; }

    /// <summary>Total candles stored for this symbol+timeframe.</summary>
    public long TotalCandles { get; set; }

    /// <summary>Whether the initial full backfill has been completed.</summary>
    public bool IsFullBackfillComplete { get; set; }

    /// <summary>Last time this record was updated (last successful fetch).</summary>
    public DateTime LastFetchedAt { get; set; }

    /// <summary>Error message if the last fetch failed (null = success).</summary>
    public string? LastError { get; set; }
}
