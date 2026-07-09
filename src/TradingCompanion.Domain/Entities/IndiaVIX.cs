namespace TradingCompanion.Domain.Entities;

/// <summary>
/// India VIX data (volatility index)
/// </summary>
public class IndiaVIX : BaseEntity
{
    public DateTime Date { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
}