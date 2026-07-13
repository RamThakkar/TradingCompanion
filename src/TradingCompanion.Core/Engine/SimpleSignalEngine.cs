using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// SIMPLE Signal Engine — 3 core setups with 2-3 conditions each.
/// 
/// Ram's trading style:
/// - 5-min candles till 10:30 (morning scalps)
/// - 15-min candles after 10:30 (main session)
/// - Trade with trend = full size, against = half size
/// - Fakeout filter: 2nd candle must confirm
/// - Max 4 trades/day
/// 
/// Setup A: Opening Range Breakout (5-min, 9:30-10:00)
/// Setup B: EMA 20 Bounce (any time, both timeframes)
/// Setup C: Range Breakout (15-min, after 10:30)
/// 
/// NO: ADX check, regime check, day avoidance, IsStrongCandle(60%), 
///     pinbar requirement, complex time windows
/// </summary>
public class SimpleSignalEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<SimpleSignalEngine> _logger;

    public SimpleSignalEngine(
        ITechnicalIndicatorService indicatorService,
        ILogger<SimpleSignalEngine> logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Evaluate ALL 3 setups on a candle close. Returns the best signal or null.
    /// </summary>
    public SimpleSignal? Evaluate(
        string symbol,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        decimal currentPrice)
    {
        if (candles.Count < 10) return null;

        var now = candles.Last().Timestamp;
        var timeOfDay = now.TimeOfDay;
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr < 5) atr = 30; // Fallback

        // Determine bias (with-trend or against)
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var isBullishBias = currentPrice > ema20;

        SimpleSignal? signal = null;

        // ===== SETUP A: Opening Range Breakout (9:30 - 10:00, 5-min candles) =====
        if (timeOfDay >= new TimeSpan(9, 30, 0) && timeOfDay <= new TimeSpan(10, 0, 0))
        {
            signal = CheckORB(candles, dailyData, atr, isBullishBias, symbol);
        }

        // ===== SETUP B: EMA 20 Bounce (any time) =====
        if (signal == null)
        {
            signal = CheckEMABounce(candles, ema20, atr, isBullishBias, symbol);
        }

        // ===== SETUP C: Range Breakout (after 10:30, 15-min candles) =====
        if (signal == null && timeOfDay >= new TimeSpan(10, 30, 0))
        {
            signal = CheckRangeBreakout(candles, atr, isBullishBias, symbol);
        }

        return signal;
    }

    /// <summary>
    /// Setup A: Opening Range Breakout
    /// Conditions:
    /// 1. Opening range (first 15 min high/low) is > 20 pts
    /// 2. Current candle closes ABOVE high or BELOW low
    /// 3. Breakout candle body > 30% of its range (not a doji)
    /// </summary>
    private SimpleSignal? CheckORB(
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        decimal atr,
        bool isBullishBias,
        string symbol)
    {
        // Find today's candles
        var today = candles.Last().Timestamp.Date;
        var todayCandles = candles.Where(c => c.Timestamp.Date == today).ToList();
        if (todayCandles.Count < 3) return null;

        // Opening range = first candle (or first 2-3 candles for 5-min)
        var openingCandles = todayCandles.Take(3).ToList(); // First 15 min (3 × 5-min candles)
        var orbHigh = openingCandles.Max(c => c.High);
        var orbLow = openingCandles.Min(c => c.Low);
        var orbRange = orbHigh - orbLow;

        // Condition 1: Range must be meaningful (> 20 pts, < 200 pts)
        if (orbRange < 20 || orbRange > 200) return null;

        var current = candles.Last();

        // Condition 2 & 3: Breakout + not a doji
        if (current.Close > orbHigh && current.BodyRatio > 0.30m)
        {
            var entry = current.Close;
            var sl = orbLow; // SL = bottom of opening range
            var direction = SignalType.BuyCall;
            var confidence = isBullishBias ? 85 : 65; // With trend = higher confidence

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "ORB Breakout (Bullish)",
                Direction = direction,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(entry - atr, 2), // SL = 1× ATR below entry
                Target1 = Math.Round(entry + atr * 1.5m, 2), // T1 = 1.5× ATR
                Target2 = Math.Round(entry + atr * 2.5m, 2), // T2 = 2.5× ATR (or next resistance)
                Confidence = confidence,
                Reason = $"ORB Break above {orbHigh:F0}. Range: {orbRange:F0}pts. Bias: {(isBullishBias ? "WITH trend" : "AGAINST trend")}",
                WithTrend = isBullishBias,
                Time = current.Timestamp
            };
        }

        if (current.Close < orbLow && current.BodyRatio > 0.30m)
        {
            var entry = current.Close;
            var sl = orbHigh;
            var direction = SignalType.BuyPut;
            var confidence = !isBullishBias ? 85 : 65;

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "ORB Breakout (Bearish)",
                Direction = direction,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(entry + atr, 2), // SL = 1× ATR above entry
                Target1 = Math.Round(entry - atr * 1.5m, 2), // T1 = 1.5× ATR
                Target2 = Math.Round(entry - atr * 2.5m, 2), // T2 = 2.5× ATR (or next support)
                Confidence = confidence,
                Reason = $"ORB Break below {orbLow:F0}. Range: {orbRange:F0}pts. Bias: {(!isBullishBias ? "WITH trend" : "AGAINST trend")}",
                WithTrend = !isBullishBias,
                Time = current.Timestamp
            };
        }

        return null;
    }

    /// <summary>
    /// Setup B: EMA 20 Bounce
    /// Conditions:
    /// 1. Price comes within 0.2% of EMA 20
    /// 2. Candle closes on the RIGHT side (above EMA for long, below for short)
    /// 3. Candle is not a doji (body > 25% of range)
    /// </summary>
    private SimpleSignal? CheckEMABounce(
        IReadOnlyList<Candle> candles,
        decimal ema20,
        decimal atr,
        bool isBullishBias,
        string symbol)
    {
        if (ema20 <= 0) return null;
        var current = candles.Last();
        var prev = candles[candles.Count - 2];

        // Condition 1: Price touched or came very close to EMA
        var tolerance = ema20 * 0.002m; // 0.2% of EMA

        // BULLISH BOUNCE: Low touched EMA, closed above
        if (current.Low <= ema20 + tolerance && current.Low >= ema20 - tolerance)
        {
            // Condition 2: Closed above EMA (bounced)
            if (current.Close > ema20)
            {
                // Condition 3: Not a doji
                if (current.BodyRatio > 0.25m && current.IsBullish)
                {
                    var entry = current.Close;
                    var confidence = isBullishBias ? 80 : 60;

                    return new SimpleSignal
                    {
                        Symbol = symbol,
                        Setup = "EMA 20 Bounce (Bullish)",
                        Direction = SignalType.BuyCall,
                        Entry = Math.Round(entry, 2),
                        StopLoss = Math.Round(entry - atr, 2), // SL = 1× ATR below
                        Target1 = Math.Round(entry + atr * 1.5m, 2), // T1 = 1.5× ATR
                        Target2 = Math.Round(entry + atr * 2.5m, 2), // T2 = next resistance (hold if trend strong)
                        Confidence = confidence,
                        Reason = $"EMA Bounce: Touched EMA {ema20:F0}, closed above at {entry:F0}. Body: {current.BodyRatio:P0}",
                        WithTrend = isBullishBias,
                        Time = current.Timestamp
                    };
                }
            }
        }

        // BEARISH BOUNCE: High touched EMA, closed below
        if (current.High >= ema20 - tolerance && current.High <= ema20 + tolerance)
        {
            if (current.Close < ema20)
            {
                if (current.BodyRatio > 0.25m && current.IsBearish)
                {
                    var entry = current.Close;
                    var confidence = !isBullishBias ? 80 : 60;

                    return new SimpleSignal
                    {
                        Symbol = symbol,
                        Setup = "EMA 20 Bounce (Bearish)",
                        Direction = SignalType.BuyPut,
                        Entry = Math.Round(entry, 2),
                        StopLoss = Math.Round(entry + atr, 2), // SL = 1× ATR above
                        Target1 = Math.Round(entry - atr * 1.5m, 2), // T1 = 1.5× ATR
                        Target2 = Math.Round(entry - atr * 2.5m, 2), // T2 = next support (hold if trend strong)
                        Confidence = confidence,
                        Reason = $"EMA Rejection: Touched EMA {ema20:F0}, closed below at {entry:F0}. Body: {current.BodyRatio:P0}",
                        WithTrend = !isBullishBias,
                        Time = current.Timestamp
                    };
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Setup C: Range Breakout (3 candle consolidation + break)
    /// Conditions:
    /// 1. Last 3 candles formed a tight range (range < 60% of ATR)
    /// 2. Current candle breaks OUT of that range
    /// 3. Breakout candle body > 25% (shows conviction)
    /// </summary>
    private SimpleSignal? CheckRangeBreakout(
        IReadOnlyList<Candle> candles,
        decimal atr,
        bool isBullishBias,
        string symbol)
    {
        if (candles.Count < 5) return null;

        // Last 3 candles BEFORE current = the consolidation range
        var rangeCandles = candles.Skip(candles.Count - 4).Take(3).ToList();
        var rangeHigh = rangeCandles.Max(c => c.High);
        var rangeLow = rangeCandles.Min(c => c.Low);
        var range = rangeHigh - rangeLow;

        // Condition 1: Range must be tight (consolidation) but not zero
        if (range < 10) return null;           // Too tight (no room)
        if (range > atr * 0.6m) return null;  // Too wide (not consolidation)

        var current = candles.Last();

        // Condition 2 & 3: Breakout above range + body shows conviction
        if (current.Close > rangeHigh && current.BodyRatio > 0.25m)
        {
            var entry = current.Close;
            var confidence = isBullishBias ? 75 : 55;

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "Range Breakout (Bullish)",
                Direction = SignalType.BuyCall,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(entry - atr, 2), // SL = 1× ATR below
                Target1 = Math.Round(entry + atr * 1.5m, 2), // T1 = 1.5× ATR (book partial)
                Target2 = Math.Round(entry + atr * 2.5m, 2), // T2 = hold if trend strong
                Confidence = confidence,
                Reason = $"Range Break above {rangeHigh:F0}. 3-candle range: {range:F0}pts. Bias: {(isBullishBias ? "WITH" : "AGAINST")}",
                WithTrend = isBullishBias,
                Time = current.Timestamp
            };
        }

        if (current.Close < rangeLow && current.BodyRatio > 0.25m)
        {
            var entry = current.Close;
            var confidence = !isBullishBias ? 75 : 55;

            return new SimpleSignal
            {
                Symbol = symbol,
                Setup = "Range Breakout (Bearish)",
                Direction = SignalType.BuyPut,
                Entry = Math.Round(entry, 2),
                StopLoss = Math.Round(entry + atr, 2), // SL = 1× ATR above
                Target1 = Math.Round(entry - atr * 1.5m, 2), // T1 = 1.5× ATR
                Target2 = Math.Round(entry - atr * 2.5m, 2), // T2 = hold if trend strong
                Confidence = confidence,
                Reason = $"Range Break below {rangeLow:F0}. 3-candle range: {range:F0}pts. Bias: {(!isBullishBias ? "WITH" : "AGAINST")}",
                WithTrend = !isBullishBias,
                Time = current.Timestamp
            };
        }

        return null;
    }
}

/// <summary>
/// Simple signal result — clean, no bloat.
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
}
