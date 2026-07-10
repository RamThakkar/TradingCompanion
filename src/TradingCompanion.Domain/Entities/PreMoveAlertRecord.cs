namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Records every Pre-Move Alert fired by the system.
/// After the predicted time passes, the system checks if the move ACTUALLY happened.
/// 
/// Result: Win = move happened (price moved > 1×ATR in predicted direction)
///         Loss = no move or moved opposite direction
/// 
/// Over time, this data tells us:
/// - Which signals are most reliable (ATR compression? Inside bar? Volume?)
/// - What score threshold should trigger alerts (maybe 50 is better than 40?)
/// - Combined signals accuracy (ATR + ADX together = 85%?)
/// </summary>
public class PreMoveAlertRecord : BaseEntity
{
    /// <summary>Symbol this alert was for.</summary>
    public string Symbol { get; set; } = string.Empty;

    /// <summary>When the alert was generated.</summary>
    public DateTime AlertTime { get; set; }

    /// <summary>Score at the time of alert (0-100).</summary>
    public int Score { get; set; }

    /// <summary>Alert level: Warm, Hot, Imminent.</summary>
    public string Level { get; set; } = string.Empty;

    /// <summary>Which signals were active (comma-separated).</summary>
    public string SignalsDetected { get; set; } = string.Empty;

    /// <summary>Predicted direction: Bullish or Bearish.</summary>
    public string PredictedDirection { get; set; } = string.Empty;

    /// <summary>Price when alert was generated.</summary>
    public decimal PriceAtAlert { get; set; }

    /// <summary>ATR at the time of alert (for measuring "big move").</summary>
    public decimal ATRAtAlert { get; set; }

    // ===== RESULT (filled after verification) =====

    /// <summary>Was the prediction correct? Null = not yet verified.</summary>
    public bool? IsWin { get; set; }

    /// <summary>Price after the expected timeframe passed.</summary>
    public decimal? PriceAfter { get; set; }

    /// <summary>Actual move in points (positive = predicted direction, negative = opposite).</summary>
    public decimal? ActualMovePoints { get; set; }

    /// <summary>How many candles after the alert did the move happen (or not).</summary>
    public int? CandlesUntilMove { get; set; }

    /// <summary>When the result was verified.</summary>
    public DateTime? VerifiedAt { get; set; }

    /// <summary>Verification notes.</summary>
    public string? VerificationNotes { get; set; }

    // ===== INDIVIDUAL SIGNAL TRACKING =====
    /// <summary>Was ATR compression detected?</summary>
    public bool HadATRCompression { get; set; }

    /// <summary>Was ADX rising detected?</summary>
    public bool HadADXRising { get; set; }

    /// <summary>Was Inside Bar / Tight Range detected?</summary>
    public bool HadInsideBar { get; set; }

    /// <summary>Was Volume drying up detected?</summary>
    public bool HadVolumeDryUp { get; set; }

    /// <summary>Was Price-EMA convergence detected?</summary>
    public bool HadEMAConvergence { get; set; }
}
