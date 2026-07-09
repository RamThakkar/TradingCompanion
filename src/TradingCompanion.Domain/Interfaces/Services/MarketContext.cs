using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Market context for signal generation
/// </summary>
public class MarketContext
{
    public string? Symbol { get; set; }
    public DayOfWeek CurrentDay { get; set; }
    public TimeSpan CurrentTime { get; set; }
    public bool IsExpiryDay { get; set; }
    public bool IsMonthlyExpiry { get; set; }
    public bool IsQuarterlyExpiry { get; set; }
    public bool IsEventDay { get; set; }
    public string? EventName { get; set; }

    public decimal VIX { get; set; }
    public decimal ATR { get; set; }
    public decimal ADX { get; set; }
    public decimal RSI { get; set; }
    public decimal VWAP { get; set; }
    public decimal CurrentPrice { get; set; }
    public MarketRegime Regime { get; set; }

    public int TradesToday { get; set; }
    public decimal DailyPnlPoints { get; set; }
    public bool HasActiveTrade { get; set; }
    public long? ActiveTradeId { get; set; }
}