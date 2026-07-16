using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Daily P&L Tracker — tracks running profit/loss, win/loss streaks, and enforces daily limits.
/// 
/// Rules:
/// 1. Track every trade result (win/loss/breakeven) with points and ₹ amount
/// 2. Stop trading if daily loss exceeds drawdown limit (default: -₹5000 or -3% capital)
/// 3. Track consecutive wins/losses for position sizing adjustments
/// 4. Reset automatically at start of each trading day
/// 5. Provide real-time P&L summary for dashboard
/// 
/// Integration:
/// - SignalEngine calls RecordTrade() after each trade completes
/// - Dashboard polls GetDailySummary() for live P&L widget
/// - PositionSizingService reads ConsecutiveLosses for risk reduction
/// </summary>
public class DailyPnLTracker : IDailyPnLTracker
{
    private readonly object _lock = new();
    private DailyPnLState _state = new();

    // Configuration
    private decimal _maxDailyLossPoints = 200m;   // Stop trading after -200 pts total loss
    private decimal _maxDailyLossAmount = 5000m;  // Stop trading after -₹5000
    private int _maxTradesPerDay = 4;

    /// <summary>
    /// Configure daily limits.
    /// </summary>
    public void Configure(decimal maxLossPoints, decimal maxLossAmount, int maxTrades)
    {
        _maxDailyLossPoints = maxLossPoints > 0 ? maxLossPoints : 200m;
        _maxDailyLossAmount = maxLossAmount > 0 ? maxLossAmount : 5000m;
        _maxTradesPerDay = maxTrades > 0 ? maxTrades : 4;
    }

    /// <summary>
    /// Record a completed trade result.
    /// </summary>
    public void RecordTrade(TradeRecord trade)
    {
        lock (_lock)
        {
            EnsureTodayState();

            _state.Trades.Add(trade);
            _state.TotalTrades++;
            _state.NetPnLPoints += trade.PnLPoints;
            _state.NetPnLAmount += trade.PnLAmount;

            if (trade.PnLPoints > 0)
            {
                _state.WinningTrades++;
                _state.TotalProfitPoints += trade.PnLPoints;
                _state.TotalProfitAmount += trade.PnLAmount;
                _state.ConsecutiveWins++;
                _state.ConsecutiveLosses = 0;
                if (_state.ConsecutiveWins > _state.MaxConsecutiveWins)
                    _state.MaxConsecutiveWins = _state.ConsecutiveWins;
            }
            else if (trade.PnLPoints < 0)
            {
                _state.LosingTrades++;
                _state.TotalLossPoints += Math.Abs(trade.PnLPoints);
                _state.TotalLossAmount += Math.Abs(trade.PnLAmount);
                _state.ConsecutiveLosses++;
                _state.ConsecutiveWins = 0;
                if (_state.ConsecutiveLosses > _state.MaxConsecutiveLosses)
                    _state.MaxConsecutiveLosses = _state.ConsecutiveLosses;
            }
            else
            {
                // Breakeven
                _state.BreakevenTrades++;
            }

            // Update peak and drawdown
            if (_state.NetPnLPoints > _state.PeakPnLPoints)
                _state.PeakPnLPoints = _state.NetPnLPoints;

            var currentDrawdown = _state.PeakPnLPoints - _state.NetPnLPoints;
            if (currentDrawdown > _state.MaxDrawdownPoints)
                _state.MaxDrawdownPoints = currentDrawdown;
        }
    }

    /// <summary>
    /// Check if trading should stop for the day.
    /// </summary>
    public TradingStatus GetTradingStatus()
    {
        lock (_lock)
        {
            EnsureTodayState();

            if (_state.TotalTrades >= _maxTradesPerDay)
                return new TradingStatus
                {
                    CanTrade = false,
                    Reason = $"Max trades reached ({_state.TotalTrades}/{_maxTradesPerDay})"
                };

            if (_state.NetPnLPoints <= -_maxDailyLossPoints)
                return new TradingStatus
                {
                    CanTrade = false,
                    Reason = $"Daily loss limit hit ({_state.NetPnLPoints:F0} pts, limit: -{_maxDailyLossPoints:F0})"
                };

            if (_state.NetPnLAmount <= -_maxDailyLossAmount)
                return new TradingStatus
                {
                    CanTrade = false,
                    Reason = $"Daily ₹ loss limit hit (₹{_state.NetPnLAmount:F0}, limit: -₹{_maxDailyLossAmount:F0})"
                };

            if (_state.ConsecutiveLosses >= 2)
                return new TradingStatus
                {
                    CanTrade = true,
                    Reason = $"Caution: {_state.ConsecutiveLosses} consecutive losses (reduced sizing)",
                    IsReducedRisk = true
                };

            return new TradingStatus { CanTrade = true, Reason = "Normal trading" };
        }
    }

    /// <summary>
    /// Get current daily P&L summary for dashboard.
    /// </summary>
    public DailyPnLSummary GetDailySummary()
    {
        lock (_lock)
        {
            EnsureTodayState();

            return new DailyPnLSummary
            {
                Date = _state.Date,
                TotalTrades = _state.TotalTrades,
                WinningTrades = _state.WinningTrades,
                LosingTrades = _state.LosingTrades,
                BreakevenTrades = _state.BreakevenTrades,
                NetPnLPoints = _state.NetPnLPoints,
                NetPnLAmount = _state.NetPnLAmount,
                TotalProfitPoints = _state.TotalProfitPoints,
                TotalLossPoints = _state.TotalLossPoints,
                WinRate = _state.TotalTrades > 0
                    ? (decimal)_state.WinningTrades / _state.TotalTrades * 100
                    : 0,
                ConsecutiveWins = _state.ConsecutiveWins,
                ConsecutiveLosses = _state.ConsecutiveLosses,
                MaxDrawdownPoints = _state.MaxDrawdownPoints,
                RemainingTrades = _maxTradesPerDay - _state.TotalTrades,
                CanTrade = GetTradingStatus().CanTrade
            };
        }
    }

    /// <summary>Get consecutive losses (for PositionSizingService).</summary>
    public int GetConsecutiveLosses()
    {
        lock (_lock)
        {
            EnsureTodayState();
            return _state.ConsecutiveLosses;
        }
    }

    /// <summary>Get net P&L points today (for PositionSizingService).</summary>
    public decimal GetNetPnLPoints()
    {
        lock (_lock)
        {
            EnsureTodayState();
            return _state.NetPnLPoints;
        }
    }

    /// <summary>Reset state if it's a new day.</summary>
    private void EnsureTodayState()
    {
        var today = TimeHelper.TodayIST;
        if (_state.Date != today)
        {
            _state = new DailyPnLState { Date = today };
        }
    }

    /// <summary>Force reset (for testing or manual override).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _state = new DailyPnLState { Date = TimeHelper.TodayIST };
        }
    }
}

/// <summary>Internal state for daily tracking.</summary>
internal class DailyPnLState
{
    public DateTime Date { get; set; } = TimeHelper.TodayIST;
    public List<TradeRecord> Trades { get; set; } = new();
    public int TotalTrades { get; set; }
    public int WinningTrades { get; set; }
    public int LosingTrades { get; set; }
    public int BreakevenTrades { get; set; }
    public decimal NetPnLPoints { get; set; }
    public decimal NetPnLAmount { get; set; }
    public decimal TotalProfitPoints { get; set; }
    public decimal TotalProfitAmount { get; set; }
    public decimal TotalLossPoints { get; set; }
    public decimal TotalLossAmount { get; set; }
    public int ConsecutiveWins { get; set; }
    public int ConsecutiveLosses { get; set; }
    public int MaxConsecutiveWins { get; set; }
    public int MaxConsecutiveLosses { get; set; }
    public decimal PeakPnLPoints { get; set; }
    public decimal MaxDrawdownPoints { get; set; }
}

/// <summary>A completed trade record.</summary>
public class TradeRecord
{
    public string Symbol { get; set; } = string.Empty;
    public SetupType Setup { get; set; }
    public SignalType SignalType { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal ExitPrice { get; set; }
    public decimal PnLPoints { get; set; }
    public decimal PnLAmount { get; set; }
    public int Quantity { get; set; }
    public int Lots { get; set; }
    public DateTime EntryTime { get; set; }
    public DateTime ExitTime { get; set; }
    public string? ExitReason { get; set; }
}

/// <summary>Trading status check result.</summary>
public class TradingStatus
{
    public bool CanTrade { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool IsReducedRisk { get; set; }
}

/// <summary>Daily P&L summary for dashboard display.</summary>
public class DailyPnLSummary
{
    public DateTime Date { get; set; }
    public int TotalTrades { get; set; }
    public int WinningTrades { get; set; }
    public int LosingTrades { get; set; }
    public int BreakevenTrades { get; set; }
    public decimal NetPnLPoints { get; set; }
    public decimal NetPnLAmount { get; set; }
    public decimal TotalProfitPoints { get; set; }
    public decimal TotalLossPoints { get; set; }
    public decimal WinRate { get; set; }
    public int ConsecutiveWins { get; set; }
    public int ConsecutiveLosses { get; set; }
    public decimal MaxDrawdownPoints { get; set; }
    public int RemainingTrades { get; set; }
    public bool CanTrade { get; set; }

    /// <summary>Short summary for dashboard widget.</summary>
    public string ShortSummary =>
        $"{(NetPnLPoints >= 0 ? "+" : "")}{NetPnLPoints:F0} pts | {WinningTrades}W {LosingTrades}L | {RemainingTrades} left";
}

/// <summary>Interface for Daily P&L Tracker.</summary>
public interface IDailyPnLTracker
{
    void RecordTrade(TradeRecord trade);
    TradingStatus GetTradingStatus();
    DailyPnLSummary GetDailySummary();
    int GetConsecutiveLosses();
    decimal GetNetPnLPoints();
    void Configure(decimal maxLossPoints, decimal maxLossAmount, int maxTrades);
    void Reset();
}
