namespace TradingCompanion.Domain.Models;

/// <summary>
/// Complete market analysis report — used for Daily, Weekly, and Monthly analysis.
/// Every field is populated with precise, actionable data. Zero ambiguity.
/// </summary>
public class AnalysisReport
{
    // ===== HEADER =====
    public string Symbol { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;       // "Daily", "Weekly", "Monthly"
    public DateTime GeneratedAt { get; set; }
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }

    // ===== VERDICT (Top-line, zero doubt) =====
    public AnalysisVerdict Verdict { get; set; } = new();

    // ===== TREND STRUCTURE =====
    public TrendStructure Trend { get; set; } = new();

    // ===== INDICATORS =====
    public IndicatorSnapshot Indicators { get; set; } = new();

    // ===== KEY LEVELS =====
    public KeyLevels Levels { get; set; } = new();

    // ===== GAME PLAN (Actionable) =====
    public GamePlan Plan { get; set; } = new();

    // ===== SETUP PERFORMANCE (Weekly/Monthly only) =====
    public List<SetupPerformanceSummary> SetupPerformance { get; set; } = new();

    // ===== P&L SUMMARY =====
    public PnLSummary PnL { get; set; } = new();
}

/// <summary>
/// The one-line verdict: direction + confidence + key level + candle pattern
/// </summary>
public class AnalysisVerdict
{
    public string Bias { get; set; } = "NEUTRAL";           // "BULLISH" / "BEARISH" / "NEUTRAL"
    public int Confidence { get; set; }                      // 0-100%
    public string Summary { get; set; } = string.Empty;      // "BULLISH above 24,280"
    public string ActionLine { get; set; } = string.Empty;   // "Buy dips near 24,280-24,300. Avoid shorts."
    public string InvalidationLevel { get; set; } = string.Empty; // "Bias flips BEARISH below 24,200"
    public string CandlePattern { get; set; } = string.Empty;    // "Bullish Hammer" / "Bearish Engulfing" / etc.
    public string CandleType { get; set; } = string.Empty;       // "BULLISH" / "BEARISH" / "NEUTRAL"
}

/// <summary>
/// Multi-timeframe trend structure
/// </summary>
public class TrendStructure
{
    public TrendDetail Daily { get; set; } = new();
    public TrendDetail Hourly { get; set; } = new();
    public TrendDetail FifteenMin { get; set; } = new();
    public string Alignment { get; set; } = "MIXED";         // "ALIGNED" / "PARTIAL" / "MIXED" / "CONFLICTING"
    public string MarketStructure { get; set; } = string.Empty; // "HH: 24,500 → HL: 24,280 → UPTREND"
}

public class TrendDetail
{
    public string Direction { get; set; } = "NEUTRAL";       // "BULLISH" / "BEARISH" / "NEUTRAL" / "RANGE"
    public string Reason { get; set; } = string.Empty;       // "Price > EMA20 by +0.6%"
    public decimal EmaValue { get; set; }
    public decimal PriceVsEma { get; set; }                  // Percentage distance from EMA
}

/// <summary>
/// All technical indicators in one snapshot
/// </summary>
public class IndicatorSnapshot
{
    public IndicatorValue EMA20 { get; set; } = new();
    public IndicatorValue EMA50 { get; set; } = new();
    public IndicatorValue ATR14 { get; set; } = new();
    public IndicatorValue ADX { get; set; } = new();
    public IndicatorValue RSI { get; set; } = new();
    public IndicatorValue VWAP { get; set; } = new();
    public IndicatorValue VIX { get; set; } = new();
    public string Regime { get; set; } = string.Empty;       // "TRENDING BULLISH"
    public string RegimeDuration { get; set; } = string.Empty; // "since 3 days"
    public decimal CurrentPrice { get; set; }
}

public class IndicatorValue
{
    public string Name { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public string Interpretation { get; set; } = string.Empty; // "BULLISH — price above"
    public string Signal { get; set; } = string.Empty;        // "bullish" / "bearish" / "neutral"
}

/// <summary>
/// All key price levels: S/R, Fibonacci, Pivots
/// </summary>
public class KeyLevels
{
    public List<PriceLevel> Resistance { get; set; } = new();
    public List<PriceLevel> Support { get; set; } = new();
    public PivotLevels Pivots { get; set; } = new();
    public FibLevels Fibonacci { get; set; } = new();
}

public class PriceLevel
{
    public decimal Price { get; set; }
    public string Label { get; set; } = string.Empty;       // "PDH — 4 touches, STRONG"
    public string Type { get; set; } = string.Empty;        // "S" or "R"
    public int Touches { get; set; }
    public string Strength { get; set; } = string.Empty;    // "STRONG" / "MODERATE" / "WEAK"
}

public class PivotLevels
{
    public decimal Pivot { get; set; }
    public decimal S1 { get; set; }
    public decimal S2 { get; set; }
    public decimal R1 { get; set; }
    public decimal R2 { get; set; }
}

public class FibLevels
{
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public string Direction { get; set; } = string.Empty;    // "Bullish retracement" or "Bearish retracement"
    public decimal Level236 { get; set; }
    public decimal Level382 { get; set; }
    public decimal Level500 { get; set; }
    public decimal Level618 { get; set; }
    public decimal Level786 { get; set; }
}

/// <summary>
/// Actionable game plan — exactly what to do
/// </summary>
public class GamePlan
{
    public string BuyZone { get; set; } = string.Empty;      // "24,280 - 24,320"
    public string SellZone { get; set; } = string.Empty;     // "24,480 - 24,500"
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public decimal StopLoss { get; set; }
    public string RiskReward { get; set; } = string.Empty;   // "1:2.5"
    public List<string> AvoidList { get; set; } = new();     // "Shorts above 24,280"
    public List<string> WatchList { get; set; } = new();     // "24,500 for breakout"
    public List<string> Cautions { get; set; } = new();      // "Expiry Thursday"
    public List<ActiveSetupInfo> ActiveSetups { get; set; } = new();
}

public class ActiveSetupInfo
{
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;       // "IN WINDOW" / "UPCOMING" / "DISABLED"
    public string Note { get; set; } = string.Empty;         // "Best fit for this bias"
}

/// <summary>
/// Setup performance for weekly/monthly review
/// </summary>
public class SetupPerformanceSummary
{
    public int SetupNumber { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Signals { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public decimal WinRate { get; set; }
    public decimal NetPoints { get; set; }
    public string Grade { get; set; } = string.Empty;        // "A+" / "A" / "B" / "C" / "D"
    public string Recommendation { get; set; } = string.Empty; // "KEEP" / "BOOST" / "REDUCE" / "DISABLE"
}

/// <summary>
/// P&L Summary
/// </summary>
public class PnLSummary
{
    public int TotalTrades { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public decimal WinRate { get; set; }
    public decimal NetPoints { get; set; }
    public decimal NetAmount { get; set; }
    public decimal BestDay { get; set; }
    public decimal WorstDay { get; set; }
    public int MaxConsecutiveWins { get; set; }
    public int MaxConsecutiveLosses { get; set; }
    public decimal ProfitFactor { get; set; }
}
