using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Represents a trading symbol (Nifty 50, Bank Nifty, Sensex)
/// </summary>
public class Symbol : BaseEntity
{
    public string Name { get; set; } = string.Empty;          // "NIFTY 50"
    public string Code { get; set; } = string.Empty;           // "NIFTY"
    public SymbolType Type { get; set; }
    public string AngelOneToken { get; set; } = string.Empty;  // Token for Angel One API
    public string Exchange { get; set; } = "NSE";              // NSE or BSE
    public decimal LotSize { get; set; }
    public decimal TickSize { get; set; }

    // Navigation Properties (Relationships)
    public ICollection<Candle>? Candles { get; set; }
    public ICollection<DailyData>? DailyData { get; set; }
    public ICollection<Signal>? Signals { get; set; }
    public ICollection<TradeJournal>? Trades { get; set; }
    public ICollection<RegimeLog>? RegimeLogs { get; set; }
}