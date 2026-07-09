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
/// Individual signal evaluation
/// </summary>
public class SignalEvaluation
{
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
}
