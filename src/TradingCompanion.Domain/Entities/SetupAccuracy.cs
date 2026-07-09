namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Rolling accuracy of each setup (6-month and 12-month windows)
/// </summary>
public class SetupAccuracy : BaseEntity
{
    public string SetupType { get; set; } = string.Empty;
    public int WindowMonths { get; set; }  // 6 or 12
    public int TotalSignals { get; set; }
    public int SuccessfulTrades { get; set; }
    public decimal WinRate { get; set; }
    public decimal AvgRiskReward { get; set; }
    public DateTime CalculatedAt { get; set; }
}