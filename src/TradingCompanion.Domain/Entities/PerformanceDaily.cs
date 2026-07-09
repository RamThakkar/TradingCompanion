namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Daily performance summary
/// </summary>
public class PerformanceDaily : BaseEntity
{
    public long SymbolId { get; set; }
    public Symbol Symbol { get; set; } = null!;

    public DateTime TradeDate { get; set; }
    public int TotalTrades { get; set; }
    public int WinningTrades { get; set; }
    public int LosingTrades { get; set; }
    public decimal TotalProfitPoints { get; set; }
    public decimal TotalLossPoints { get; set; }
    public decimal NetProfitPoints { get; set; }
    public decimal WinRate { get; set; }
    public decimal AvgRiskReward { get; set; }
}