using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Entities;

/// <summary>
/// Represents a price candle for a specific time frame
/// </summary>
public class Candle : BaseEntity
{
    public long SymbolId { get; set; }
    public Symbol Symbol { get; set; } = null!;

    public TimeFrame TimeFrame { get; set; }  // OneMinute, FiveMinute, FifteenMinute, Daily
    public DateTime Timestamp { get; set; }

    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }

    // ===== DERIVED PROPERTIES (Calculated, not stored in DB) =====
    public decimal Range => High - Low;
    public decimal Body => Math.Abs(Close - Open);
    public decimal UpperWick => High - Math.Max(Open, Close);
    public decimal LowerWick => Math.Min(Open, Close) - Low;

    public decimal WickRatio => Range > 0 ? (UpperWick + LowerWick) / Range : 0;
    public decimal BodyRatio => Range > 0 ? Body / Range : 0;

    public bool IsBullish => Close > Open;
    public bool IsBearish => Close < Open;
    public bool IsDoji => Body < Range * 0.2m;

    public bool IsPinbar => Body < Range * 0.3m &&
                            (UpperWick > Range * 0.6m || LowerWick > Range * 0.6m);

    public bool IsStrongBullish => IsBullish && BodyRatio > 0.6m && UpperWick < Body * 0.3m;
    public bool IsStrongBearish => IsBearish && BodyRatio > 0.6m && LowerWick < Body * 0.3m;

    public CandleStrength Strength
    {
        get
        {
            if (IsStrongBullish) return CandleStrength.StrongBullish;
            if (IsStrongBearish) return CandleStrength.StrongBearish;
            if (IsDoji) return CandleStrength.Doji;
            if (IsPinbar && IsBullish) return CandleStrength.BullishPinbar;
            if (IsPinbar && IsBearish) return CandleStrength.BearishPinbar;
            return CandleStrength.Neutral;
        }
    }
}