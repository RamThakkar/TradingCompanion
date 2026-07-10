using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Log of market regime for each month
/// </summary>
public class RegimeLog : BaseEntity
{
    public long SymbolId { get; set; }
    public Symbol Symbol { get; set; } = null!;

    public DateTime RegimeDate { get; set; }
    public MarketRegime Regime { get; set; }
    public int Score { get; set; }

    // ===== SCORECARD DETAILS =====
    public decimal? MonthlyRangePercent { get; set; }
    public decimal? ADXValue { get; set; }
    public decimal? EMAPercentage { get; set; }
    public decimal? VIXAverage { get; set; }

    public new bool IsActive { get; set; } = true;
}