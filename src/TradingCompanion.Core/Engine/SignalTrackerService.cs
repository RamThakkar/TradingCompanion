using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Tracks signals fired per day for duplicate detection, caps, cooldown, and consecutive losses.
/// Used by both SpecSignalEngine (live) and SimpleSignalEngine (legacy backtest).
/// </summary>
public class DailySignalTracker
{
    private readonly HashSet<string> _firedSetups = new();
    private readonly Dictionary<string, int> _consecutiveLosses = new();
    private readonly HashSet<string> _disabledSetups = new();

    public int TotalSignals { get; set; }
    [Obsolete("EMA Bounce setup removed. Kept for backward compatibility.")]
    public int EmaBounceCount { get; set; }
    public DateTime LastTradeCloseTime { get; set; } = DateTime.MinValue;

    public bool HasFired(string setupKey) => _firedSetups.Contains(setupKey);
    public void RecordSignal(string setupKey) => _firedSetups.Add(setupKey);

    /// <summary>15-min cooldown after last trade closes.</summary>
    public bool IsInCooldown(DateTime now) =>
        LastTradeCloseTime != DateTime.MinValue && (now - LastTradeCloseTime).TotalMinutes < 15;

    public void RecordTradeClose(DateTime closeTime) => LastTradeCloseTime = closeTime;

    /// <summary>Record a trade result. If loss, increment consecutive count. If win, reset.</summary>
    public void RecordTradeResult(string setupName, bool isWin)
    {
        var key = setupName.ToUpper();
        if (isWin)
        {
            _consecutiveLosses[key] = 0;
        }
        else
        {
            _consecutiveLosses.TryGetValue(key, out var current);
            _consecutiveLosses[key] = current + 1;

            // Stage 13: 4 consecutive losses in same setup → disable for rest of session
            // (Testing with 4; will reduce to 2 when going live)
            if (_consecutiveLosses[key] >= 4)
            {
                _disabledSetups.Add(key);
            }
        }
    }

    /// <summary>Check if a setup is disabled due to 4 consecutive losses today.</summary>
    public bool IsSetupDisabled(string setupName) =>
        _disabledSetups.Contains(setupName.ToUpper());
}

/// <summary>
/// Singleton service that maintains signal dedup state across scoped DI lifetimes.
/// Used during live trading so that each candle-close scope sees the same day's tracker.
/// Also holds shared state for SpecSignalEngine (day classifications, compression states).
/// </summary>
public class SignalTrackerService
{
    private readonly Dictionary<string, DailySignalTracker> _trackers = new();
    private readonly object _lock = new();

    // Shared state for SpecSignalEngine (persists across scopes)
    public Dictionary<string, CompressionState> CompressionStates { get; } = new();
    public Dictionary<string, DayClassification> DayClassifications { get; } = new();

    public DailySignalTracker GetOrCreateTracker(string dayKey)
    {
        lock (_lock)
        {
            if (!_trackers.TryGetValue(dayKey, out var tracker))
            {
                tracker = new DailySignalTracker();
                _trackers[dayKey] = tracker;

                // Clean old entries (keep last 9 — 3 symbols x 3 days)
                if (_trackers.Count > 9)
                {
                    var oldest = _trackers.Keys.OrderBy(k => k).First();
                    _trackers.Remove(oldest);
                }
            }
            return tracker;
        }
    }
}

/// <summary>
/// Simple signal result from SimpleSignalEngine (legacy).
/// Still used by /api/backtest/simple endpoint.
/// </summary>
public class SimpleSignal
{
    public string Symbol { get; set; } = string.Empty;
    public string Setup { get; set; } = string.Empty;
    public SignalType Direction { get; set; }
    public decimal Entry { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public int Confidence { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool WithTrend { get; set; }
    public DateTime Time { get; set; }

    public string Grade => Confidence >= 80 ? "A+" : Confidence >= 70 ? "A" : Confidence >= 60 ? "B" : "C";
    public decimal RiskPoints => Math.Abs(Entry - StopLoss);
    public decimal RewardPoints => Math.Abs(Target1 - Entry);
    public decimal RiskReward => RiskPoints > 0 ? Math.Round(RewardPoints / RiskPoints, 1) : 0;
    public string? MarketContext { get; set; }
}
