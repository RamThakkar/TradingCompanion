namespace TradingCompanion.Core.Backtesting;

/// <summary>
/// Stage 16 — Transaction Cost Calculator.
/// 
/// Real-world costs that erode edge:
/// 1. Brokerage: ₹40 per trade (flat fee, both entry + exit = ₹40 total round-trip)
/// 2. Slippage: 0.1% of entry price (market impact, bid-ask spread, execution delay)
///
/// For index options (NIFTY ~24000, BANKNIFTY ~52000):
/// - Brokerage in points: ₹40 / lot-value-per-point
///   NIFTY lot = 25 qty → ₹40 / 25 = 1.6 pts per trade
///   BANKNIFTY lot = 15 qty → ₹40 / 15 = 2.67 pts per trade
/// - Slippage: 0.1% × entry → ~24 pts (NIFTY) or ~52 pts (BANKNIFTY)
///
/// Simplified approach (conservative): Convert ₹40 to points using a standard lot size,
/// and apply 0.1% slippage on entry price. This slightly overestimates costs (safer).
/// </summary>
public static class TransactionCostCalculator
{
    /// <summary>Fixed brokerage per round-trip trade in ₹.</summary>
    private const decimal BrokerageRupees = 40m;

    /// <summary>Slippage as percentage of entry price (0.1%).</summary>
    private const decimal SlippagePercent = 0.001m;

    /// <summary>Default lot size for point conversion (NIFTY=25, conservative).</summary>
    private const decimal DefaultLotSize = 25m;

    /// <summary>
    /// Apply transaction costs to a backtest trade.
    /// Sets BrokerageCost and SlippageCost fields on the trade.
    /// </summary>
    public static void ApplyCosts(BacktestTrade trade)
    {
        // Brokerage: ₹40 / lot_size = cost in points
        var lotSize = GetLotSize(trade.Symbol);
        trade.BrokerageCost = Math.Round(BrokerageRupees / lotSize, 2);

        // Slippage: 0.1% of entry price (covers bid-ask spread + execution delay)
        trade.SlippageCost = Math.Round(trade.EntryPrice * SlippagePercent, 2);
    }

    /// <summary>
    /// Get lot size for a symbol (determines how ₹ costs convert to points).
    /// </summary>
    private static decimal GetLotSize(string symbol)
    {
        return symbol.ToUpper() switch
        {
            "NIFTY" => 25m,
            "BANKNIFTY" => 15m,
            "SENSEX" => 10m,
            _ => DefaultLotSize
        };
    }

    /// <summary>
    /// Calculate total transaction costs for a set of trades (summary stat).
    /// </summary>
    public static (decimal totalBrokerage, decimal totalSlippage, decimal totalCost) 
        CalculateTotalCosts(IEnumerable<BacktestTrade> trades)
    {
        var totalBrokerage = trades.Sum(t => t.BrokerageCost);
        var totalSlippage = trades.Sum(t => t.SlippageCost);
        return (totalBrokerage, totalSlippage, totalBrokerage + totalSlippage);
    }
}
