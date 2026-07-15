using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Models;

/// <summary>
/// Signal result DTO for broadcasting to clients via SignalR.
/// This is NOT a database entity — it's a transient model used for real-time communication.
/// </summary>
public class SignalResult
{
    public string Symbol { get; set; } = string.Empty;
    public SignalType SignalType { get; set; }
    public SetupType Setup { get; set; }
    public string SetupName { get; set; } = string.Empty;
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public decimal RiskRewardRatio { get; set; }
    public decimal ConfidenceScore { get; set; }
    public decimal ProbabilityScore { get; set; }
    public string? Reason { get; set; }
    public DateTime GeneratedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool IsRecommended { get; set; }
    public int Rank { get; set; }
    public string? MarketContext { get; set; }
}
