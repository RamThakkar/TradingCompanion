namespace TradingCompanion.Application.DTOs;

/// <summary>
/// Daily technical data response DTO.
/// </summary>
public class DailyDataDto
{
    public string Symbol { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }
    public decimal EMA20 { get; set; }
    public decimal EMA50 { get; set; }
    public decimal ATR14 { get; set; }
    public decimal ADX14 { get; set; }
    public decimal RSI14 { get; set; }
    public decimal VWAP { get; set; }
    public decimal PDH { get; set; }
    public decimal PDL { get; set; }
    public decimal PDO { get; set; }
    public decimal PDC { get; set; }
}
