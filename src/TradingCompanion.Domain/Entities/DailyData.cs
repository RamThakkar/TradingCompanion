namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Daily technical data for a symbol
/// </summary>
public class DailyData : BaseEntity
{
    public long SymbolId { get; set; }
    public Symbol Symbol { get; set; } = null!;

    public DateTime Date { get; set; }

    // Raw OHLC
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }

    // ===== TECHNICAL INDICATORS =====
    public decimal EMA20 { get; set; }
    public decimal EMA50 { get; set; }
    public decimal ATR14 { get; set; }
    public decimal ADX14 { get; set; }
    public decimal RSI14 { get; set; }
    public decimal VWAP { get; set; }

    // ===== PREVIOUS DAY PIVOTS =====
    public decimal PDH { get; set; }  // Previous Day High
    public decimal PDL { get; set; }  // Previous Day Low
    public decimal PDO { get; set; }  // Previous Day Open
    public decimal PDC { get; set; }  // Previous Day Close

    // ===== MONTHLY & QUARTERLY =====
    public decimal MonthlyOpen { get; set; }
    public decimal QuarterlyOpen { get; set; }

    // ===== DERIVED =====
    public decimal DayRange => High - Low;
    public bool IsBullishDay => Close > Open;
    public bool IsBearishDay => Close < Open;
}