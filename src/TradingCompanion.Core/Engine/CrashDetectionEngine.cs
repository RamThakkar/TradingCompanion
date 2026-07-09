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

                alert.ConfidenceScore = Math.Min(100, alert.ConfidenceScore + (conditionsMet * 5));

                _logger.LogWarning(
                    "CRASH DETECTED: {Symbol} at {Price:F2} | Type: {Type} | Confidence: {Confidence}%",
                    symbolCode, currentCandle.Close, alert.Type, alert.ConfidenceScore);

                _latestAlert = alert;
            }
            else
            {
                alert.ConfidenceScore = 0;
                alert.Type = CrashType.None;
            }

            // ===== PRE-CRASH DETECTION =====
            if (!alert.IsCrashDetected)
            {
                if (await DetectSqueezeAsync(candles, dailyData))
                {
                    alert.Indicators.Add("Squeeze Detected - Potential Crash Ahead");
                    alert.ConfidenceScore = 30;
                    alert.RecommendedAction = "WATCH - Prepare for breakdown";
                }

                if (await DetectInstitutionalDumpingAsync(candles))
                {
                    alert.Indicators.Add("Institutional Dumping Detected");
                    alert.ConfidenceScore = Math.Max(alert.ConfidenceScore, 40);
                    alert.RecommendedAction = "CAUTION - Potential sell-off";
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in CrashDetectionEngine for {Symbol}", symbolCode);
        }

        if (alert.IsCrashDetected)
        {
            _latestAlert = alert;
        }

        return alert;
    }

    public Task<bool> IsCrashConfirmedAsync(CrashAlert alert)
    {
        if (!alert.IsCrashDetected) return Task.FromResult(false);

        if (alert.ConfidenceScore < 70) return Task.FromResult(false);
        if (alert.Indicators.Count < 4) return Task.FromResult(false);

        return Task.FromResult(true);
    }

    public Task<CrashAlert> GetLatestAlertAsync(string symbolCode)
    {
        if (_latestAlert != null && _latestAlert.Symbol == symbolCode)
        {
            return Task.FromResult(_latestAlert);
        }

        return Task.FromResult(new CrashAlert
        {
            Symbol = symbolCode,
            IsCrashDetected = false,
            Type = CrashType.None,
            ConfidenceScore = 0,
            Indicators = new List<string>(),
            DetectedAt = DateTime.UtcNow
        });
    }

    private Task<bool> DetectSqueezeAsync(IReadOnlyList<Candle> candles, DailyData dailyData)
    {
        if (candles.Count < 10) return Task.FromResult(false);

        var recentCandles = candles.TakeLast(10).ToList();
        var avgRange = recentCandles.Average(c => c.Range);
        var currentRange = recentCandles.Last().Range;

        if (currentRange < avgRange * 0.7m)
        {
            var price = recentCandles.Last().Close;
            var ema = _indicatorService.CalculateEMA(candles, 20);
            var distance = Math.Abs(price - ema) / ema;

            if (distance < 0.002m)
            {
                return Task.FromResult(true);
            }
        }

        return Task.FromResult(false);
    }

    private Task<bool> DetectInstitutionalDumpingAsync(IReadOnlyList<Candle> candles)
    {
        if (candles.Count < 5) return Task.FromResult(false);

        var last3 = candles.TakeLast(3).ToList();

        // Large red candles with small wicks = institutional selling
        var largeRedCount = last3.Count(c => c.IsBearish && c.Body > 30 && c.WickRatio < 0.2m);
        if (largeRedCount >= 2)
        {
            return Task.FromResult(true);
        }

        // Consecutive lower lows with increasing volume
        var last5 = candles.TakeLast(5).ToList();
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
                return Task.FromResult(true);
            }
        }

        return Task.FromResult(false);
    }
}
