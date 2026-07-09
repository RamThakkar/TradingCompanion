namespace TradingCompanion.Application.DTOs;

/// <summary>
/// Trade journal response DTO.
/// </summary>
public class TradeDto
{
    public long Id { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public decimal? ExitPrice { get; set; }
    public int Quantity { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? SetupUsed { get; set; }
    public string? Notes { get; set; }
    public decimal? ProfitPoints { get; set; }
    public decimal? RiskRewardAchieved { get; set; }
    public DateTime EntryTime { get; set; }
    public DateTime? ExitTime { get; set; }
}
