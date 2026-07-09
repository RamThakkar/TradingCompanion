using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Real-time crash detection engine - detects market crashes without news
/// Using: Range Expansion, ADX Spike, VWAP Deviation, Support Breakdown, Consecutive Red Candles
/// </summary>
public class CrashDetectionEngine : ICrashDetectionEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<CrashDetectionEngine> _logger;
    private CrashAlert? _latestAlert;

    public CrashDetectionEngine(
        ITechnicalIndicatorService indicatorService,
        ILogger<CrashDetectionEngine> logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    public async Task<CrashAlert> DetectCrashAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        var alert = new CrashAlert
        {
            Symbol = symbolCode,
            IsCrashDetected = false,
            Type = CrashType.None,
            Indicators = new List<string>(),
            ConfidenceScore = 0,
            DetectedAt = DateTime.UtcNow
        };

        try
        {
            if (candles.Count < 5) return alert;

            var currentCandle = candles.Last();
            var previousCandle = candles.ElementAtOrDefault(candles.Count - 2);
            var previous5Candles = candles.TakeLast(5).ToList();

            int conditionsMet = 0;
            int totalConditions = 5;

            // ===== CONDITION 1: Range Expansion (Volatility Spike) =====
            var avgRange = previous5Candles.Average(c => c.Range);
            var currentRange = currentCandle.Range;

            if (currentRange > avgRange * 2m)
            {
                conditionsMet++;
                alert.Indicators.Add($"Range Expansion: {currentRange:F2} (2x avg {avgRange:F2})");
                alert.ConfidenceScore += 20;
            }

            // ===== CONDITION 2: ADX Spike (> 35) =====
            var adx = _indicatorService.CalculateADX(candles, 14);
            if (adx > 35)
            {
                conditionsMet++;
                alert.Indicators.Add($"ADX Spike: {adx:F2}");
                alert.ConfidenceScore += 20;
            }

            // ===== CONDITION 3: VWAP Deviation (> 3%) =====
            var vwap = _indicatorService.CalculateVWAP(candles);
            if (vwap > 0)
            {
                var deviation = Math.Abs(currentCandle.Close - vwap) / vwap * 100;
                if (deviation > 3m)
                {
                    conditionsMet++;
                    alert.Indicators.Add($"VWAP Deviation: {deviation:F2}%");
                    alert.ConfidenceScore += 20;
                }
            }

            // ===== CONDITION 4: Consecutive Red Candles =====
            var consecutiveRed = 0;
            for (int i = candles.Count - 1; i >= 0; i--)
            {
                if (candles[i].IsBearish && candles[i].Body > 20)
                    consecutiveRed++;
                else
                    break;
            }

            if (consecutiveRed >= 2)
            {
                conditionsMet++;
                alert.Indicators.Add($"Consecutive Red Candles: {consecutiveRed}");
                alert.ConfidenceScore += 20;
            }

            // ===== CONDITION 5: Support Breakdown =====
            var supportLevel = dailyData.PDL;
            if (currentCandle.Close < supportLevel && (previousCandle == null || previousCandle.Close >= supportLevel))
            {
                conditionsMet++;
                alert.Indicators.Add($"Support Breakdown: {supportLevel:F2}");
                alert.ConfidenceScore += 20;
            }

            // ===== DETERMINE IF CRASH IS DETECTED =====
            if (conditionsMet >= 3)
            {
                alert.IsCrashDetected = true;
                alert.TriggerPrice = currentCandle.Close;
                alert.CurrentPrice = currentCandle.Close;

                // Determine crash type
                if (conditionsMet >= 4)
                {
                    alert.Type = CrashType.FlashCrash;
                    alert.RecommendedAction = "SELL - High Confidence";
                }
                else if (currentCandle.Body > 50)
                {
                    alert.Type = CrashType.PanicSelloff;
                    alert.RecommendedAction = "SELL - Medium Confidence";
                }
                else
                {
                    alert.Type = CrashType.Breakdown;
                    alert.RecommendedAction = "SELL - Caution";
                }

                // Calculate confidence score
                alert.ConfidenceScore = Math.Min(100, alert.ConfidenceScore + (conditionsMet * 5));

                // Log the crash detection
                _logger.LogWarning($"🚨 CRASH DETECTED: {symbolCode} at {currentCandle.Close:F2} | Type: {alert.Type} | Confidence: {alert.ConfidenceScore}%");

                // Cache the alert
                _latestAlert = alert;
            }
            else
            {
                // No crash detected, but still store some context
                alert.ConfidenceScore = 0;
                alert.Type = CrashType.None;

                if (alert.Indicators.Any())
                {
                    _logger.LogDebug($"Crash indicators triggered but not enough: {string.Join(", ", alert.Indicators)}");
                }
            }

            // ===== ADDITIONAL CHECKS: Pre-Crash Detection =====
            // Check for squeeze (pre-crash condition)
            if (!alert.IsCrashDetected)
            {
                var squeezeDetected = await DetectSqueezeAsync(candles, dailyData);
                if (squeezeDetected)
                {
                    alert.Indicators.Add("Squeeze Detected - Potential Crash Ahead");
                    alert.ConfidenceScore = 30; // Low confidence but watch out
                    alert.RecommendedAction = "WATCH - Prepare for breakdown";
                }
            }

            // Check for institutional dumping
            if (!alert.IsCrashDetected)
            {
                var dumpingDetected = await DetectInstitutionalDumpingAsync(candles);
                if (dumpingDetected)
                {
                    alert.Indicators.Add("Institutional Dumping Detected");
                    alert.ConfidenceScore = Math.Max(alert.ConfidenceScore, 40);
                    alert.RecommendedAction = "CAUTION - Potential sell-off";
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in CrashDetectionEngine");
        }

        // Always store the latest alert
        if (alert.IsCrashDetected)
        {
            _latestAlert = alert;
        }

        await Task.CompletedTask;
        return alert;
    }

    public async Task<bool> IsCrashConfirmedAsync(CrashAlert alert)
    {
        if (!alert.IsCrashDetected) return false;

        // A crash is confirmed if:
        // 1. Confidence score > 70%
        // 2. At least 4 indicators are triggered
        // 3. Price is still below the trigger price (recovery hasn't happened)

        if (alert.ConfidenceScore < 70) return false;
        if (alert.Indicators.Count < 4) return false;

        // If we have current price data, check if recovery has started
        // This would need access to latest price
        return await Task.FromResult(true);
    }

    public async Task<CrashAlert> GetLatestAlertAsync(string symbolCode)
    {
        if (_latestAlert != null && _latestAlert.Symbol == symbolCode)
        {
            return await Task.FromResult(_latestAlert);
        }

        return await Task.FromResult(new CrashAlert
        {
            Symbol = symbolCode,
            IsCrashDetected = false,
            Type = CrashType.None,
            ConfidenceScore = 0,
            Indicators = new List<string>(),
            DetectedAt = DateTime.UtcNow
        });
    }

    private async Task<bool> DetectSqueezeAsync(IReadOnlyList<Candle> candles, DailyData dailyData)
    {
        if (candles.Count < 10) return false;

        var recentCandles = candles.TakeLast(10).ToList();
        var avgRange = recentCandles.Average(c => c.Range);
        var currentRange = recentCandles.Last().Range;

        // Squeeze: Range is shrinking (30% below average) and price is hugging EMA
        if (currentRange < avgRange * 0.7m)
        {
            var price = recentCandles.Last().Close;
            var ema = _indicatorService.CalculateEMA(candles, 20);
            var distance = Math.Abs(price - ema) / ema;

            if (distance < 0.002m) // 0.2% from EMA
            {
                return await Task.FromResult(true);
            }
        }

        return await Task.FromResult(false);
    }

    private async Task<bool> DetectInstitutionalDumpingAsync(IReadOnlyList<Candle> candles)
    {
        if (candles.Count < 5) return false;

        var last5 = candles.TakeLast(5).ToList();
        var last3 = candles.TakeLast(3).ToList();

        // Check for large red candles with small wicks (institutional selling)
        var largeRedCount = last3.Count(c => c.IsBearish && c.Body > 30 && c.WickRatio < 0.2m);
        if (largeRedCount >= 2)
        {
            return await Task.FromResult(true);
        }

        // Check for consecutive lower lows with increasing volume
        var isLowerLow = true;
        for (int i = 1; i < last5.Count; i++)
        {
            if (last5[i].Low >= last5[i - 1].Low)
            {
                isLowerLow = false;
                break;
            }
        }

        if (isLowerLow)
        {
            var volumes = last5.Select(c => c.Volume).ToList();
            var isIncreasingVolume = true;
            for (int i = 1; i < volumes.Count; i++)
            {
                if (volumes[i] < volumes[i - 1])
                {
                    isIncreasingVolume = false;
                    break;
                }
            }

            if (isIncreasingVolume)
            {
                return await Task.FromResult(true);
            }
        }

        return await Task.FromResult(false);
    }

    Task<Domain.Interfaces.Services.CrashAlert> ICrashDetectionEngine.DetectCrashAsync(string symbolCode, IReadOnlyList<Candle> candles, DailyData dailyData, MarketContext context)
    {
        throw new NotImplementedException();
    }

    public Task<bool> IsCrashConfirmedAsync(Domain.Interfaces.Services.CrashAlert alert)
    {
        throw new NotImplementedException();
    }

    Task<Domain.Interfaces.Services.CrashAlert> ICrashDetectionEngine.GetLatestAlertAsync(string symbolCode)
    {
        throw new NotImplementedException();
    }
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