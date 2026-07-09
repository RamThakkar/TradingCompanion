namespace TradingCompanion.Application.DTOs;

/// <summary>
/// Candle response DTO — only the data clients need.
/// Excludes navigation properties and internal IDs.
/// </summary>
public class CandleDto
{
    public string TimeFrame { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }
}
