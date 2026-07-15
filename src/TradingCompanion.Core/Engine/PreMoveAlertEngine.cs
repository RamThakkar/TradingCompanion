using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Pre-Move Alert Engine — Detects when a big movement is ABOUT TO happen.
/// 
/// This fires BEFORE the signal engine generates a trade signal.
/// Purpose: alert the user "GET READY, something is building" so they're
/// mentally prepared when the actual signal fires 5-10 minutes later.
/// 
/// Checks 5 pre-move conditions. Score 0-100:
/// - 0-20: Normal (no alert)
/// - 20-40: Mild buildup (no visual)
/// - 40-60: WARM — show amber icon on dashboard
/// - 60-80: HOT — flashing amber alert
/// - 80-100: IMMINENT — flashing red/green, sound beep if enabled
/// 
/// Conditions checked:
/// 1. ATR Compression (candle ranges shrinking vs average)
/// 2. ADX Rising (from below 20 → approaching 25)
/// 3. Inside Bar / Tight Range (compression pattern)
/// 4. Volume Drying Up (last candles below average)
/// 5. Price Converging on EMA20 (gap closing)
/// </summary>
public class PreMoveAlertEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;

    public PreMoveAlertEngine(ITechnicalIndicatorService indicatorService)
    {
        _indicatorService = indicatorService;
    }

    /// <summary>
    /// Analyze current market state and return a pre-move alert if conditions suggest
    /// a big move is about to happen.
    /// 
    /// Call this every candle close (before signal generation).
    /// </summary>
    public PreMoveAlert Analyze(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        var alert = new PreMoveAlert
        {
            Symbol = symbolCode,
            AnalyzedAt = DateTime.UtcNow,
            Signals = new List<string>(),
            Score = 0,
            Level = PreMoveLevel.Normal
        };

        if (candles.Count < 20) return alert;

        // Skip when market is closed (before 9:30 AM or after 3:30 PM IST)
        var istNow = DateTime.UtcNow.AddHours(5.5);
        if (istNow.TimeOfDay < new TimeSpan(9, 30, 0) || istNow.TimeOfDay > new TimeSpan(15, 30, 0)
            || istNow.DayOfWeek == DayOfWeek.Saturday || istNow.DayOfWeek == DayOfWeek.Sunday)
        {
            alert.Level = PreMoveLevel.MarketClosed;
            return alert;
        }

        var currentCandle = candles.Last();
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr < 5) return alert;

        // ===== CONDITION 1: ATR Compression (ranges shrinking) =====
        var last5Ranges = candles.TakeLast(5).Select(c => c.Range).ToList();
        var avgRange5 = last5Ranges.Average();
        var compressionRatio = atr > 0 ? avgRange5 / atr : 1;

        if (compressionRatio < 0.5m) // Last 5 candles avg range < 50% of ATR
        {
            alert.Score += 25;
            alert.Signals.Add($"ATR compression: ranges at {compressionRatio * 100:F0}% of normal");
        }
        else if (compressionRatio < 0.7m)
        {
            alert.Score += 12;
            alert.Signals.Add($"Mild compression: ranges at {compressionRatio * 100:F0}% of normal");
        }

        // ===== CONDITION 2: ADX Rising (trend about to start) =====
        var currentADX = _indicatorService.CalculateADX(candles, 14);
        var prevCandles = candles.Take(candles.Count - 1).ToList();
        var prevADX = prevCandles.Count >= 14 ? _indicatorService.CalculateADX(prevCandles, 14) : currentADX;

        var adxSlope = currentADX - prevADX;

        if (currentADX < 25 && currentADX > 20 && adxSlope > 1.5m) // Rising toward 25
        {
            alert.Score += 20;
            alert.Signals.Add($"ADX rising: {prevADX:F0} → {currentADX:F0} (approaching trend threshold)");
        }
        else if (currentADX < 20 && adxSlope > 1m) // Very early stage
        {
            alert.Score += 10;
            alert.Signals.Add($"ADX waking up: {currentADX:F0} (slope +{adxSlope:F1})");
        }

        // ===== CONDITION 3: Inside Bar / Tight Range =====
        if (candles.Count >= 3)
        {
            var c1 = candles[candles.Count - 2]; // Previous candle
            var c0 = currentCandle;              // Current candle

            // Inside bar: current candle fits inside previous
            var isInsideBar = c0.High < c1.High && c0.Low > c1.Low;

            // Very tight range: last 3 candles total range < 1× ATR
            var last3High = candles.TakeLast(3).Max(c => c.High);
            var last3Low = candles.TakeLast(3).Min(c => c.Low);
            var last3Range = last3High - last3Low;
            var isTightRange = last3Range < atr * 1.0m;

            if (isInsideBar)
            {
                alert.Score += 22;
                alert.Signals.Add("Inside bar detected — next candle decides direction");
            }
            else if (isTightRange)
            {
                alert.Score += 15;
                alert.Signals.Add($"Tight range: 3 candles in {last3Range:F0}pts ({last3Range / atr:F1}× ATR)");
            }
        }

        // ===== CONDITION 4: Volume Drying Up =====
        if (candles.Count >= 10)
        {
            var avgVolume10 = candles.TakeLast(10).Average(c => c.Volume);
            var recentVolume = candles.TakeLast(3).Average(c => c.Volume);

            if (avgVolume10 > 0 && recentVolume < avgVolume10 * 0.5m)
            {
                alert.Score += 18;
                alert.Signals.Add($"Volume drying up: recent {recentVolume:F0} vs avg {avgVolume10:F0} (−{(1 - recentVolume / avgVolume10) * 100:F0}%)");
            }
        }

        // ===== CONDITION 5: Price Converging on EMA20 =====
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        if (ema20 > 0)
        {
            var gapPercent = Math.Abs(currentCandle.Close - ema20) / ema20 * 100;

            // Check if gap is CLOSING (was further before, now closer)
            if (candles.Count >= 5)
            {
                var candle5Ago = candles[candles.Count - 5];
                var prevGap = Math.Abs(candle5Ago.Close - ema20) / ema20 * 100;

                if (prevGap > gapPercent && gapPercent < 0.2m) // Gap closing AND now < 0.2%
                {
                    alert.Score += 15;
                    alert.Signals.Add($"Price converging on EMA20: gap {gapPercent:F2}% (was {prevGap:F2}%)");
                }
            }
        }

        // ===== DETERMINE ALERT LEVEL =====
        alert.Score = Math.Min(100, alert.Score);

        alert.Level = alert.Score switch
        {
            >= 80 => PreMoveLevel.Imminent,
            >= 60 => PreMoveLevel.Hot,
            >= 40 => PreMoveLevel.Warm,
            >= 20 => PreMoveLevel.Mild,
            _ => PreMoveLevel.Normal
        };

        // Set direction hint (which way the move might go)
        if (alert.Level >= PreMoveLevel.Warm)
        {
            // Calculate compression range (last 5 candles high/low)
            var rangeCandles = candles.TakeLast(5);
            alert.RangeHigh = rangeCandles.Max(c => c.High);
            alert.RangeLow = rangeCandles.Min(c => c.Low);

            var ema = _indicatorService.CalculateEMA(candles, 20);
            if (currentCandle.Close > ema)
                alert.DirectionHint = "Likely BULLISH (price above EMA)";
            else if (currentCandle.Close < ema)
                alert.DirectionHint = "Likely BEARISH (price below EMA)";
            else
                alert.DirectionHint = "Direction unclear — wait for breakout";

            alert.ExpectedIn = alert.Level == PreMoveLevel.Imminent
                ? "1-2 candles (15-30 min)"
                : "2-4 candles (30-60 min)";
        }

        return alert;
    }
}

/// <summary>Pre-move alert result — sent to dashboard.</summary>
public class PreMoveAlert
{
    public string Symbol { get; set; } = string.Empty;
    public DateTime AnalyzedAt { get; set; }
    public int Score { get; set; }
    public PreMoveLevel Level { get; set; }
    public List<string> Signals { get; set; } = new();
    public string? DirectionHint { get; set; }
    public string? ExpectedIn { get; set; }

    /// <summary>Compression range high — breakout above this = bullish</summary>
    public decimal RangeHigh { get; set; }
    /// <summary>Compression range low — break below this = bearish</summary>
    public decimal RangeLow { get; set; }

    /// <summary>Should we show alert on dashboard?</summary>
    public bool ShouldAlert => Level >= PreMoveLevel.Warm;
}

/// <summary>How imminent is the move?</summary>
public enum PreMoveLevel
{
    Normal = 0,    // Nothing happening (no visual)
    Mild = 1,      // Some compression (no visual)
    Warm = 2,      // Alert visible — amber icon on dashboard
    Hot = 3,       // Flashing amber — "Get ready!"
    Imminent = 4,  // Flashing bright — "Move in 1-2 candles!"
    MarketClosed = 5 // Market not open — show "Market Closed"
}
