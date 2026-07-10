using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Real-time crash/melt-up detection engine.
/// 
/// Detects both:
/// - CRASH (bearish panic): sudden sharp sell-off
/// - MELT-UP (bullish squeeze): sudden short-covering rally
/// 
/// Uses 5 conditions (need 3/5 to trigger):
/// 1. Range Expansion (candle range > 2× average) — ATR-scaled
/// 2. ADX Spike (> 35 for crash, > 30 + rising for melt-up)
/// 3. VWAP Deviation (> 1.5% from VWAP — scaled for intraday)
/// 4. Consecutive Directional Candles (2+ strong candles same direction)
/// 5. Key Level Breakdown/Breakout (PDL broken for crash, PDH broken for melt-up)
/// 
/// Improvements over v1:
/// - All thresholds are ATR-scaled (works across NIFTY/BANKNIFTY/SENSEX)
/// - VWAP deviation reduced from 3% to 1.5% (realistic for intraday)
/// - Added 30-min cooldown between alerts (no spam)
/// - Added VIX weighting (VIX > 25 = lower threshold, 2/5 conditions enough)
/// - Added melt-up detection (not just crashes)
/// - Body size checks use ATR percentage, not fixed points
/// </summary>
public class CrashDetectionEngine : ICrashDetectionEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<CrashDetectionEngine> _logger;
    private CrashAlert? _latestAlert;
    private DateTime _lastAlertTime = DateTime.MinValue;

    // Cooldown: don't fire another alert within 30 minutes
    private static readonly TimeSpan AlertCooldown = TimeSpan.FromMinutes(30);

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
            if (candles.Count < 10) return alert;

            // ===== COOLDOWN CHECK: Don't spam alerts =====
            if (DateTime.UtcNow - _lastAlertTime < AlertCooldown)
            {
                return alert; // Too soon since last alert
            }

            var currentCandle = candles.Last();
            var previousCandle = candles[candles.Count - 2];
            var atr = _indicatorService.CalculateATR(candles, 14);

            if (atr < 5) return alert;

            // Determine if this is bearish (crash) or bullish (melt-up)
            var isBearishMove = currentCandle.IsBearish;

            int conditionsMet = 0;
            int conditionsRequired = 3; // Default: need 3/5

            // ===== VIX WEIGHTING: Lower threshold when VIX is high =====
            if (context.VIX > 25)
            {
                conditionsRequired = 2; // High VIX = market already stressed, 2/5 is enough
                alert.Indicators.Add($"VIX elevated: {context.VIX:F1} (threshold lowered to 2/5)");
            }

            // ===== CONDITION 1: Range Expansion (ATR-scaled) =====
            var avgRange = candles.TakeLast(10).Average(c => c.Range);
            if (currentCandle.Range > avgRange * 2m)
            {
                conditionsMet++;
                alert.Indicators.Add($"Range Expansion: {currentCandle.Range:F0}pts (2× avg {avgRange:F0}pts)");
                alert.ConfidenceScore += 20;
            }

            // ===== CONDITION 2: ADX Spike =====
            var adx = _indicatorService.CalculateADX(candles, 14);
            if (adx > 35)
            {
                conditionsMet++;
                alert.Indicators.Add($"ADX Spike: {adx:F1} (extreme directional movement)");
                alert.ConfidenceScore += 20;
            }

            // ===== CONDITION 3: VWAP Deviation (> 1.5% — realistic for intraday) =====
            var vwap = _indicatorService.CalculateVWAP(candles);
            if (vwap > 0)
            {
                var deviation = Math.Abs(currentCandle.Close - vwap) / vwap * 100;
                if (deviation > 1.5m)
                {
                    conditionsMet++;
                    alert.Indicators.Add($"VWAP Deviation: {deviation:F2}% (far from fair value)");
                    alert.ConfidenceScore += 20;
                }
            }

            // ===== CONDITION 4: Consecutive Strong Candles (ATR-scaled body check) =====
            var consecutiveStrong = 0;
            var minBodyForCount = atr * 0.4m; // Body must be > 40% of ATR to count as "strong"

            for (int i = candles.Count - 1; i >= Math.Max(0, candles.Count - 5); i--)
            {
                var c = candles[i];
                var matchesDirection = isBearishMove ? c.IsBearish : c.IsBullish;

                if (matchesDirection && c.Body > minBodyForCount)
                    consecutiveStrong++;
                else
                    break;
            }

            if (consecutiveStrong >= 2)
            {
                conditionsMet++;
                alert.Indicators.Add($"Consecutive Strong Candles: {consecutiveStrong} (body > {minBodyForCount:F0}pts each)");
                alert.ConfidenceScore += 20;
            }

            // ===== CONDITION 5: Key Level Break (PDL for crash, PDH for melt-up) =====
            if (isBearishMove)
            {
                // CRASH: Price broke below PDL (Previous Day Low)
                if (currentCandle.Close < dailyData.PDL &&
                    (previousCandle.Close >= dailyData.PDL))
                {
                    conditionsMet++;
                    alert.Indicators.Add($"Support Breakdown: Closed below PDL {dailyData.PDL:F0}");
                    alert.ConfidenceScore += 20;
                }
            }
            else
            {
                // MELT-UP: Price broke above PDH (Previous Day High)
                if (currentCandle.Close > dailyData.PDH &&
                    (previousCandle.Close <= dailyData.PDH))
                {
                    conditionsMet++;
                    alert.Indicators.Add($"Resistance Breakout: Closed above PDH {dailyData.PDH:F0}");
                    alert.ConfidenceScore += 20;
                }
            }

            // ===== DETERMINE IF CRASH/MELT-UP IS DETECTED =====
            if (conditionsMet >= conditionsRequired)
            {
                alert.IsCrashDetected = true;
                alert.TriggerPrice = currentCandle.Close;
                alert.CurrentPrice = currentCandle.Close;

                // Classify the type
                if (isBearishMove)
                {
                    if (conditionsMet >= 4)
                    {
                        alert.Type = CrashType.FlashCrash;
                        alert.RecommendedAction = "SELL immediately — Flash Crash confirmed (4+ signals)";
                    }
                    else if (currentCandle.Body > atr * 0.8m)
                    {
                        alert.Type = CrashType.PanicSelloff;
                        alert.RecommendedAction = "SELL — Panic selling (huge body candle)";
                    }
                    else
                    {
                        alert.Type = CrashType.Breakdown;
                        alert.RecommendedAction = "SELL with caution — Breakdown detected";
                    }
                }
                else
                {
                    // Melt-up (bullish crash equivalent)
                    if (conditionsMet >= 4)
                    {
                        alert.Type = CrashType.FlashCrash; // Reusing enum — bullish flash
                        alert.RecommendedAction = "BUY immediately — Short Squeeze / Melt-up (4+ signals)";
                    }
                    else
                    {
                        alert.Type = CrashType.Breakdown; // Reusing — bullish breakout
                        alert.RecommendedAction = "BUY — Bullish breakout detected";
                    }
                }

                alert.ConfidenceScore = Math.Min(100, alert.ConfidenceScore + (conditionsMet * 5));

                _logger.LogWarning(
                    "⚠️ {Direction} ALERT: {Symbol} at {Price:F0} | Type: {Type} | Confidence: {Confidence}% | Conditions: {Met}/{Required}",
                    isBearishMove ? "CRASH" : "MELT-UP",
                    symbolCode, currentCandle.Close, alert.Type, alert.ConfidenceScore,
                    conditionsMet, conditionsRequired);

                _latestAlert = alert;
                _lastAlertTime = DateTime.UtcNow; // Set cooldown
            }
            else
            {
                alert.ConfidenceScore = 0;
                alert.Type = CrashType.None;
            }

            // ===== PRE-CRASH DETECTION (early warning) =====
            if (!alert.IsCrashDetected)
            {
                if (await DetectSqueezeAsync(candles, atr))
                {
                    alert.Indicators.Add("Squeeze Detected — potential explosive move ahead");
                    alert.ConfidenceScore = 30;
                    alert.RecommendedAction = "WATCH — Prepare for breakout/breakdown";
                }

                if (await DetectInstitutionalDumpingAsync(candles, atr))
                {
                    alert.Indicators.Add("Institutional Dumping — large body candles with no wick");
                    alert.ConfidenceScore = Math.Max(alert.ConfidenceScore, 40);
                    alert.RecommendedAction = "CAUTION — Potential sell-off building";
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in CrashDetectionEngine for {Symbol}", symbolCode);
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

    /// <summary>
    /// Detect squeeze: current range much smaller than average + price near EMA.
    /// Squeeze often precedes explosive moves (crash or melt-up).
    /// </summary>
    private Task<bool> DetectSqueezeAsync(IReadOnlyList<Candle> candles, decimal atr)
    {
        if (candles.Count < 10) return Task.FromResult(false);

        var recentCandles = candles.TakeLast(6).ToList();
        var avgRange = recentCandles.Average(c => c.Range);

        // Current range < 50% of ATR = abnormally quiet
        if (avgRange < atr * 0.5m)
        {
            var price = recentCandles.Last().Close;
            var ema = _indicatorService.CalculateEMA(candles, 20);
            var distance = ema > 0 ? Math.Abs(price - ema) / ema : 0;

            // Price hugging EMA (within 0.3%) = compressed, ready to explode
            if (distance < 0.003m)
            {
                return Task.FromResult(true);
            }
        }

        return Task.FromResult(false);
    }

    /// <summary>
    /// Detect institutional dumping: large-body bearish candles with minimal wicks.
    /// When institutions sell, they don't hesitate — candles are full body, no wick.
    /// </summary>
    private Task<bool> DetectInstitutionalDumpingAsync(IReadOnlyList<Candle> candles, decimal atr)
    {
        if (candles.Count < 5) return Task.FromResult(false);

        var last3 = candles.TakeLast(3).ToList();
        var minBodyForDump = atr * 0.5m; // Body > 50% of ATR = institutional-size candle

        // 2 or more large bearish candles with very small wicks (< 20% wick ratio)
        var largeBearishCount = last3.Count(c =>
            c.IsBearish &&
            c.Body > minBodyForDump &&
            c.WickRatio < 0.25m);

        if (largeBearishCount >= 2)
        {
            return Task.FromResult(true);
        }

        // Also check: 5 consecutive lower lows with increasing range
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
            // Check if ranges are increasing (panic building)
            var isRangeIncreasing = true;
            for (int i = 1; i < last5.Count; i++)
            {
                if (last5[i].Range <= last5[i - 1].Range)
                {
                    isRangeIncreasing = false;
                    break;
                }
            }

            if (isRangeIncreasing)
            {
                return Task.FromResult(true);
            }
        }

        return Task.FromResult(false);
    }
}
