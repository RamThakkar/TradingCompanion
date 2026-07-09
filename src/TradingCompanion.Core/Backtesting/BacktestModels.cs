using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Backtesting;

/// <summary>
/// Result of a complete backtest run.
/// </summary>
public class BacktestResult
{
    public string SymbolCode { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int TotalCandles { get; set; }

    // Trades
    public List<BacktestTrade> Trades { get; set; } = new();

    // Summary statistics (calculated after run)
    public int TotalTrades { get; set; }
    public int WinningTrades { get; set; }
    public int LosingTrades { get; set; }
    public int T1Hits { get; set; }
    public int T2Hits { get; set; }
    public int SLHits { get; set; }
    public int Expired { get; set; }
    public decimal WinRate { get; set; }
    public decimal TotalProfitPoints { get; set; }
    public decimal TotalLossPoints { get; set; }
    public decimal NetProfitPoints { get; set; }
    public decimal AvgWin { get; set; }
    public decimal AvgLoss { get; set; }
    public decimal ProfitFactor { get; set; }
    public decimal AvgRiskReward { get; set; }
    public decimal MaxDrawdown { get; set; }
    public int MaxConsecutiveWins { get; set; }
    public int MaxConsecutiveLosses { get; set; }

    // Per-setup breakdown
    public List<SetupBacktestSummary> SetupBreakdown { get; set; } = new();

    public void CalculateStatistics()
    {
        TotalTrades = Trades.Count;
        if (TotalTrades == 0) return;

        WinningTrades = Trades.Count(t => t.Status is BacktestTradeStatus.T1Hit or BacktestTradeStatus.T2Hit or BacktestTradeStatus.ExpiredProfit);
        LosingTrades = Trades.Count(t => t.Status is BacktestTradeStatus.SLHit or BacktestTradeStatus.Expired);
        T1Hits = Trades.Count(t => t.Status == BacktestTradeStatus.T1Hit);
        T2Hits = Trades.Count(t => t.Status == BacktestTradeStatus.T2Hit);
        SLHits = Trades.Count(t => t.Status == BacktestTradeStatus.SLHit);
        Expired = Trades.Count(t => t.Status is BacktestTradeStatus.Expired or BacktestTradeStatus.ExpiredProfit);

        WinRate = TotalTrades > 0 ? (decimal)WinningTrades / TotalTrades * 100 : 0;

        var wins = Trades.Where(t => t.ProfitPoints > 0).ToList();
        var losses = Trades.Where(t => t.ProfitPoints <= 0).ToList();

        TotalProfitPoints = wins.Sum(t => t.ProfitPoints);
        TotalLossPoints = Math.Abs(losses.Sum(t => t.ProfitPoints));
        NetProfitPoints = TotalProfitPoints - TotalLossPoints;

        AvgWin = wins.Any() ? wins.Average(t => t.ProfitPoints) : 0;
        AvgLoss = losses.Any() ? Math.Abs(losses.Average(t => t.ProfitPoints)) : 0;

        ProfitFactor = TotalLossPoints > 0 ? TotalProfitPoints / TotalLossPoints : 0;
        AvgRiskReward = AvgLoss > 0 ? AvgWin / AvgLoss : 0;

        // Max drawdown
        decimal peak = 0, drawdown = 0, maxDd = 0;
        decimal runningPnl = 0;
        foreach (var trade in Trades.OrderBy(t => t.EntryTime))
        {
            runningPnl += trade.ProfitPoints;
            if (runningPnl > peak) peak = runningPnl;
            drawdown = peak - runningPnl;
            if (drawdown > maxDd) maxDd = drawdown;
        }
        MaxDrawdown = maxDd;

        // Max consecutive wins/losses
        int consWins = 0, consLosses = 0, maxW = 0, maxL = 0;
        foreach (var trade in Trades.OrderBy(t => t.EntryTime))
        {
            if (trade.ProfitPoints > 0) { consWins++; consLosses = 0; }
            else { consLosses++; consWins = 0; }
            if (consWins > maxW) maxW = consWins;
            if (consLosses > maxL) maxL = consLosses;
        }
        MaxConsecutiveWins = maxW;
        MaxConsecutiveLosses = maxL;

        // Per-setup breakdown
        SetupBreakdown = Trades
            .GroupBy(t => t.Setup)
            .Select(g => new SetupBacktestSummary
            {
                Setup = g.Key,
                SetupName = g.Key.ToString(),
                TotalTrades = g.Count(),
                Wins = g.Count(t => t.ProfitPoints > 0),
                Losses = g.Count(t => t.ProfitPoints <= 0),
                WinRate = g.Count() > 0 ? (decimal)g.Count(t => t.ProfitPoints > 0) / g.Count() * 100 : 0,
                TotalProfit = g.Sum(t => t.ProfitPoints),
                AvgProfit = g.Average(t => t.ProfitPoints)
            })
            .OrderByDescending(s => s.WinRate)
            .ToList();
    }
}

/// <summary>
/// Individual trade from a backtest.
/// </summary>
public class BacktestTrade
{
    public string Symbol { get; set; } = string.Empty;
    public SetupType Setup { get; set; }
    public SignalType SignalType { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public decimal ExitPrice { get; set; }
    public decimal ProfitPoints { get; set; }
    public DateTime EntryTime { get; set; }
    public DateTime ExitTime { get; set; }
    public BacktestTradeStatus Status { get; set; }
    public int HoldCandles { get; set; }
    public string? Reason { get; set; }
}

/// <summary>
/// Per-setup summary in a backtest run.
/// </summary>
public class SetupBacktestSummary
{
    public SetupType Setup { get; set; }
    public string SetupName { get; set; } = string.Empty;
    public int TotalTrades { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public decimal WinRate { get; set; }
    public decimal TotalProfit { get; set; }
    public decimal AvgProfit { get; set; }
}

/// <summary>
/// Trade outcome status in backtest.
/// </summary>
public enum BacktestTradeStatus
{
    SLHit,
    T1Hit,
    T2Hit,
    Expired,        // Max hold time reached, closed at loss
    ExpiredProfit   // Max hold time reached, closed at profit
}
