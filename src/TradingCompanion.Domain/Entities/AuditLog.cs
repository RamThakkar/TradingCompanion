namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Audit log for tracking important system events:
/// authentication, regime changes, signal generation, errors, data backfill completions.
/// </summary>
public class AuditLog : BaseEntity
{
    /// <summary>Event category: Auth, Signal, Trade, Regime, Backfill, Error, System.</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>What happened (short description).</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Detailed message or JSON payload.</summary>
    public string? Details { get; set; }

    /// <summary>Related symbol code (if applicable).</summary>
    public string? SymbolCode { get; set; }

    /// <summary>Severity: Info, Warning, Error, Critical.</summary>
    public string Severity { get; set; } = "Info";

    /// <summary>Source service/class that generated this event.</summary>
    public string? Source { get; set; }

    /// <summary>Correlation ID for tracing related events.</summary>
    public string? CorrelationId { get; set; }
}
