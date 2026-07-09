using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Record of a trade taken by the user
/// </summary>
public class TradeJournal : BaseEntity
{
    public long SymbolId { get; set; }
    public Symbol Symbol { get; set; } = null!;

    public long? SignalId { get; set; }  // Optional link to the signal that generated this trade
    public Signal? Signal { get; set; }

    // ===== TRADE DETAILS =====
    public string Direction { get; set; } = string.Empty;  // "Long", "Short"
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public decimal? ExitPrice { get; set; }
    public int Quantity { get; set; }

    // ===== STATUS =====
    public TradeStatus Status { get; set; }  // Open, Closed, SLHit, T1Hit, T2Hit, ManuallyClosed
    public string? SetupUsed { get; set; }
    public string? Notes { get; set; }

    // ===== P&L =====
    public decimal? ProfitPoints { get; set; }
    public decimal? ProfitAmount { get; set; }
    public decimal? RiskRewardAchieved { get; set; }

    // ===== TIMESTAMPS =====
    public DateTime EntryTime { get; set; }
    public DateTime? ExitTime { get; set; }

    // ===== USER (Future Multi-User Support) =====
    public string? UserId { get; set; }
}