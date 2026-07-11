using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Position Sizing Service — calculates lot size based on risk management rules.
/// 
/// Core principle: Risk a FIXED % of capital per trade, NOT a fixed lot size.
/// This means:
/// - Tight SL (small ATR) → larger lot size → same ₹ risk
/// - Wide SL (large ATR) → smaller lot size → same ₹ risk
/// 
/// Lot sizes for Indian index derivatives:
/// - NIFTY: 25 qty per lot
/// - BANKNIFTY: 15 qty per lot  
/// - SENSEX: 10 qty per lot
/// 
/// Example (₹5L capital, 1% risk = ₹5000 per trade):
/// - NIFTY SL = 35pts → qty = 5000/35 = 142 → 5 lots (125 qty)
/// - BANKNIFTY SL = 90pts → qty = 5000/90 = 55 → 3 lots (45 qty)
/// - SENSEX SL = 120pts → qty = 5000/120 = 41 → 4 lots (40 qty)
/// </summary>
public class PositionSizingService : IPositionSizingService
{
    // Default configuration (can be overridden via appsettings)
    private readonly object _configLock = new();
    private decimal _capitalAmount = 500_000m;       // ₹5 Lakhs default
    private decimal _riskPercentPerTrade = 1.0m;     // 1% risk per trade
    private decimal _maxRiskPercentPerDay = 3.0m;    // Max 3% daily risk
    private decimal _reducedRiskPercent = 0.5m;      // After 2 losses, reduce to 0.5%

    // Lot sizes for Indian indices (as of 2026)
    // NIFTY: 75 qty per lot → updated to 65
    // BANKNIFTY: 30 qty per lot → updated to 35
    // SENSEX: 20 qty per lot
    private static readonly Dictionary<string, int> LotSizes = new()
    {
        { "NIFTY", 65 },
        { "BANKNIFTY", 35 },
        { "SENSEX", 20 }
    };

    /// <summary>
    /// Configure capital and risk parameters.
    /// Call this at startup or when user updates settings.
    /// </summary>
    public void Configure(decimal capital, decimal riskPercent, decimal maxDailyRiskPercent)
    {
        lock (_configLock)
        {
            _capitalAmount = capital > 0 ? capital : 500_000m;
            _riskPercentPerTrade = riskPercent > 0 ? Math.Min(riskPercent, 5m) : 1.0m;
            _maxRiskPercentPerDay = maxDailyRiskPercent > 0 ? Math.Min(maxDailyRiskPercent, 10m) : 3.0m;
        }
    }

    /// <summary>
    /// Calculate position size for a trade.
    /// 
    /// Formula: Qty = RiskAmount / SL_Points
    /// Then round DOWN to nearest lot size.
    /// </summary>
    public PositionSizeResult Calculate(
        string symbolCode,
        decimal entryPrice,
        decimal stopLoss,
        int consecutiveLosses = 0,
        decimal dailyPnlPoints = 0)
    {
        var result = new PositionSizeResult { Symbol = symbolCode };

        // Get lot size for this symbol
        var lotSize = LotSizes.GetValueOrDefault(symbolCode.ToUpper(), 25);
        result.LotSize = lotSize;

        // Calculate SL distance in points
        var slDistance = Math.Abs(entryPrice - stopLoss);
        if (slDistance <= 0)
        {
            result.Reason = "Invalid SL distance (0 or negative)";
            return result;
        }
        result.SLPoints = slDistance;

        // Determine risk % (reduce after consecutive losses)
        var effectiveRiskPercent = consecutiveLosses >= 2
            ? _reducedRiskPercent
            : _riskPercentPerTrade;
        result.RiskPercent = effectiveRiskPercent;

        // Check daily risk limit
        var dailyRiskUsed = Math.Abs(dailyPnlPoints) * lotSize; // Approximate
        var maxDailyRisk = _capitalAmount * (_maxRiskPercentPerDay / 100m);
        if (dailyRiskUsed >= maxDailyRisk)
        {
            result.Reason = $"Daily risk limit reached ({_maxRiskPercentPerDay}% = ₹{maxDailyRisk:F0})";
            result.Lots = 0;
            result.Quantity = 0;
            return result;
        }

        // Calculate risk amount in ₹
        var riskAmount = _capitalAmount * (effectiveRiskPercent / 100m);
        result.RiskAmount = riskAmount;

        // Calculate quantity: how many units can we trade with this risk?
        var rawQty = riskAmount / slDistance;
        result.RawQuantity = rawQty;

        // Round DOWN to nearest lot
        var lots = (int)Math.Floor(rawQty / lotSize);
        lots = Math.Max(1, lots); // Minimum 1 lot
        lots = Math.Min(lots, GetMaxLots(symbolCode)); // Cap at max

        result.Lots = lots;
        result.Quantity = lots * lotSize;
        result.ActualRiskAmount = result.Quantity * slDistance;
        result.ActualRiskPercent = _capitalAmount > 0
            ? (result.ActualRiskAmount / _capitalAmount) * 100m
            : 0;

        result.Reason = consecutiveLosses >= 2
            ? $"Reduced risk ({effectiveRiskPercent}%) after {consecutiveLosses} consecutive losses"
            : $"Standard risk ({effectiveRiskPercent}%)";

        return result;
    }

    /// <summary>
    /// Get maximum lots allowed per symbol (risk cap).
    /// </summary>
    private static int GetMaxLots(string symbolCode)
    {
        return symbolCode.ToUpper() switch
        {
            "NIFTY" => 15,       // 975 qty max (65 × 15)
            "BANKNIFTY" => 17,   // 595 qty max (35 × 17)
            "SENSEX" => 25,      // 500 qty max (20 × 25)
            _ => 10
        };
    }

    /// <summary>Get current capital configuration.</summary>
    public decimal GetCapital() => _capitalAmount;

    /// <summary>Get risk per trade %.</summary>
    public decimal GetRiskPercent() => _riskPercentPerTrade;
}

/// <summary>
/// Result of position size calculation.
/// </summary>
public class PositionSizeResult
{
    public string Symbol { get; set; } = string.Empty;
    public int LotSize { get; set; }
    public int Lots { get; set; }
    public int Quantity { get; set; }
    public decimal SLPoints { get; set; }
    public decimal RiskPercent { get; set; }
    public decimal RiskAmount { get; set; }
    public decimal ActualRiskAmount { get; set; }
    public decimal ActualRiskPercent { get; set; }
    public decimal RawQuantity { get; set; }
    public string? Reason { get; set; }

    /// <summary>Human-readable summary.</summary>
    public string Summary =>
        $"{Lots} lots ({Quantity} qty) | Risk: ₹{ActualRiskAmount:F0} ({ActualRiskPercent:F1}%) | SL: {SLPoints:F0} pts";
}

/// <summary>
/// Interface for Position Sizing Service.
/// </summary>
public interface IPositionSizingService
{
    PositionSizeResult Calculate(string symbolCode, decimal entryPrice, decimal stopLoss, int consecutiveLosses = 0, decimal dailyPnlPoints = 0);
    void Configure(decimal capital, decimal riskPercent, decimal maxDailyRiskPercent);
    decimal GetCapital();
    decimal GetRiskPercent();
}
