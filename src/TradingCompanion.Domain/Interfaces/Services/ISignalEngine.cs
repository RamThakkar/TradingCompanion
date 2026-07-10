using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Models;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Core signal generation engine
/// </summary>
public interface ISignalEngine
{
    Task<SignalEngineResult> GenerateSignalsAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context);

    Task<SignalEngineResult> EvaluateAllSetupsAsync(
        string symbolCode,
        Candle latestCandle,
        DailyData dailyData,
        MarketContext context);

    Task<Signal?> GetBestSignalAsync(string symbolCode);

    Task<SignalResult> GenerateBestSignalAsync(string symbolCode);
}

/// <summary>
/// Result of signal generation
/// </summary>
public class SignalEngineResult
{
    public string Symbol { get; set; } = string.Empty;
    public bool HasSignals { get; set; }
    public List<SignalEvaluation> AllSignals { get; set; } = new();
    public SignalEvaluation? BestSignal { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Individual signal evaluation — enriched with market context at signal time.
/// </summary>
public class SignalEvaluation
{
    // ===== CORE SIGNAL =====
    public SetupType Setup { get; set; }
    public SignalType SignalType { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public decimal RiskReward { get; set; }
    public decimal ConfidenceScore { get; set; }
    public decimal ProbabilityScore { get; set; }
    public string? Reason { get; set; }
    public int Rank { get; set; }
    public bool IsRecommended { get; set; }
    public bool IsTriggered { get; set; }
    public string SetupName => Setup.ToString();

    // ===== ENRICHMENT (added at signal time for analysis) =====

    /// <summary>Market direction: Bullish, Bearish, Neutral (based on price vs EMA20)</summary>
    public string Direction { get; set; } = "Neutral";

    /// <summary>Strength of the trigger candle: StrongBullish, StrongBearish, Doji, Pinbar, Neutral</summary>
    public string CandleStrength { get; set; } = "Neutral";

    /// <summary>Nearest Fibonacci level if within 0.3% (e.g., "61.8%", "38.2%", or "None")</summary>
    public string FibLevel { get; set; } = "None";

    /// <summary>Is the signal aligned with Fibonacci support/resistance?</summary>
    public bool HasFibConfluence { get; set; }
}
