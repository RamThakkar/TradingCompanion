using TradingCompanion.Domain.Entities;


namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Engine for detecting market crashes and extreme moves
/// </summary>
public interface ICrashDetectionEngine
{
    Task<CrashAlert> DetectCrashAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context);

    Task<bool> IsCrashConfirmedAsync(CrashAlert alert);
    Task<CrashAlert> GetLatestAlertAsync(string symbolCode);
}

/// <summary>
/// Crash alert model
/// </summary>
public class CrashAlert
{
    public string Symbol { get; set; } = string.Empty;
    public bool IsCrashDetected { get; set; }
    public CrashType Type { get; set; }
    public decimal TriggerPrice { get; set; }
    public decimal CurrentPrice { get; set; }
    public DateTime DetectedAt { get; set; }
    public int ConfidenceScore { get; set; }
    public List<string> Indicators { get; set; } = new();
    public string? RecommendedAction { get; set; }
}

public enum CrashType
{
    None,
    VolatilitySpike,
    Breakdown,
    FlashCrash,
    PanicSelloff
}