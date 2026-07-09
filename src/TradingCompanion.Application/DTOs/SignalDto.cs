namespace TradingCompanion.Application.DTOs;

/// <summary>
/// Signal response DTO — what the API returns to clients.
/// Never expose the raw Signal entity.
/// </summary>
public class SignalDto
{
    public long Id { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public string Setup { get; set; } = string.Empty;
    public string SignalType { get; set; } = string.Empty;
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
    public bool IsTaken { get; set; }
}
