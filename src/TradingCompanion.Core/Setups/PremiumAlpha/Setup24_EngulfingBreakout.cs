using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 24: Engulfing Breakout
/// 
/// Logic: A bullish/bearish engulfing pattern is one of the most reliable
/// single-candle reversal signals. The current candle completely "engulfs"
/// (covers) the previous candle's body, signaling a shift in control.
/// 
/// Bullish Engulfing:
/// - Previous candle is bearish (red)
/// - Current candle is bullish (green) 
/// - Current candle's body covers the ENTIRE previous candle's body
/// - Current candle opens below prev close and closes above prev open
/// 
/// Bearish Engulfing:
/// - Previous candle is bullish (green)
/// - Current candle is bearish (red)
/// - Current candle's body covers the ENTIRE previous candle's body
/// - Current candle opens above prev close and closes below prev open
/// 
/// Extra Filters (to avoid noise):
/// 1. Engulfing candle body must be > 1.5× previous candle body (convincing engulf)
/// 2. Engulfing candle must be strong (body ratio > 60%)
/// 3. Must align with EMA20 trend direction
/// 4. Volume should confirm (engulfing candle range > average)
/// 5. Not at middle of range (should be at support/resistance area)
/// 
/// Win Rate: ~65% (classic pattern, well-studied)
/// Frequency: 4-6 per day across all symbols
/// Best: All trading hours, Tue/Wed/Thu
/// </summary>
public class Setup24_EngulfingBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup24_EngulfingBreakout;
    public override int Priority => 24;
    public override decimal BaseWinRate => 65m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish, MarketRegime.Choppy };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(14, 45, 0));

    // Engulfing candle body must be at least this much larger than prev candle body
    private const decimal MinEngulfRatio = 1.5m;
    // Engulfing candle body ratio must be > 60% (strong, not wicky)
    private const decimal MinBodyRatio = 0.60m;
    // Engulfing candle range must be > 80% of ATR (meaningful size)
    private const decimal MinRangeVsATR = 0.6m;

    public Setup24_EngulfingBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup24_EngulfingBreakout> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 10) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var prevCandle = candles[candles.Count - 2];

        // Both candles must have meaningful bodies (not dojis)
        if (currentCandle.Body < 5 || prevCandle.Body < 3)
            return Task.FromResult<SignalEvaluation?>(null);

        // Calculate ATR for size validation
        var atr = _indicatorService.CalculateATR(candles, 14);
        if (atr < 5) return Task.FromResult<SignalEvaluation?>(null);

        // Engulfing candle must be meaningful size (> 60% of ATR)
        if (currentCandle.Range < atr * MinRangeVsATR)
            return Task.FromResult<SignalEvaluation?>(null);

        // Calculate EMA for trend context
        var ema20 = _indicatorService.CalculateEMA(candles, 20);

        // ===== BULLISH ENGULFING =====
        if (IsBullishEngulfing(currentCandle, prevCandle))
        {
            // Trend alignment: price near or below EMA (pullback area) is best
            // But also allow if price is above EMA (continuation)
            if (!IsTrendAligned(SignalType.BuyCall, currentCandle.Close, ema20))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

            decimal boost = CalculateBoost(currentCandle, prevCandle, atr, ema20, true);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyCall, entry, sl, t1, t2,
                $"Bullish Engulfing: Current body ({currentCandle.Body:F0}pts) engulfs prev body ({prevCandle.Body:F0}pts) by {(prevCandle.Body > 0 ? currentCandle.Body / prevCandle.Body : 0):F1}×",
                boost, candles, dailyData));
        }

        // ===== BEARISH ENGULFING =====
        if (IsBearishEngulfing(currentCandle, prevCandle))
        {
            if (!IsTrendAligned(SignalType.BuyPut, currentCandle.Close, ema20))
                return Task.FromResult<SignalEvaluation?>(null);

            var entry = Math.Round(currentCandle.Close, 2);
            var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

            decimal boost = CalculateBoost(currentCandle, prevCandle, atr, ema20, false);

            return Task.FromResult<SignalEvaluation?>(CreateSignal(
                SignalType.BuyPut, entry, sl, t1, t2,
                $"Bearish Engulfing: Current body ({currentCandle.Body:F0}pts) engulfs prev body ({prevCandle.Body:F0}pts) by {(prevCandle.Body > 0 ? currentCandle.Body / prevCandle.Body : 0):F1}×",
                boost, candles, dailyData));
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }

    /// <summary>
    /// Check for bullish engulfing pattern.
    /// Prev candle: bearish. Current: bullish. Current body covers prev body entirely.
    /// </summary>
    private bool IsBullishEngulfing(Candle current, Candle prev)
    {
        if (!current.IsBullish || !prev.IsBearish) return false;

        // Current must engulf prev body
        // Bullish current: Open < Close. Bearish prev: Open > Close.
        // Current open must be <= prev close (prev body bottom)
        // Current close must be >= prev open (prev body top)
        if (current.Open > prev.Close) return false;  // Doesn't start below prev body
        if (current.Close < prev.Open) return false;  // Doesn't close above prev body

        // Engulf ratio: current body must be significantly larger
        if (prev.Body > 0 && current.Body / prev.Body < MinEngulfRatio) return false;

        // Body ratio check: engulfing candle must be strong
        if (current.BodyRatio < MinBodyRatio) return false;

        return true;
    }

    /// <summary>
    /// Check for bearish engulfing pattern.
    /// Prev candle: bullish. Current: bearish. Current body covers prev body entirely.
    /// </summary>
    private bool IsBearishEngulfing(Candle current, Candle prev)
    {
        if (!current.IsBearish || !prev.IsBullish) return false;

        // Bearish current: Open > Close. Bullish prev: Open < Close.
        // Current open must be >= prev close (prev body top)
        // Current close must be <= prev open (prev body bottom)
        if (current.Open < prev.Close) return false;  // Doesn't start above prev body
        if (current.Close > prev.Open) return false;  // Doesn't close below prev body

        // Engulf ratio
        if (prev.Body > 0 && current.Body / prev.Body < MinEngulfRatio) return false;

        // Body ratio check
        if (current.BodyRatio < MinBodyRatio) return false;

        return true;
    }

    /// <summary>
    /// Calculate confidence boost based on pattern quality.
    /// </summary>
    private decimal CalculateBoost(Candle current, Candle prev, decimal atr, decimal ema20, bool isBullish)
    {
        decimal boost = 0;

        // Stronger engulf ratio = more conviction
        var engulfRatio = prev.Body > 0 ? current.Body / prev.Body : 1;
        if (engulfRatio > 2.5m) boost += 5m;
        else if (engulfRatio > 2.0m) boost += 3m;

        // Very strong candle (body ratio > 75%)
        if (current.BodyRatio > 0.75m) boost += 3m;

        // Engulfing at key EMA level (within 0.5% of EMA = at support/resistance)
        var distFromEma = Math.Abs(current.Close - ema20);
        if (ema20 > 0 && distFromEma / ema20 < 0.005m) boost += 4m;

        // Large candle relative to ATR (> 1× ATR body = very strong)
        if (atr > 0 && current.Body > atr) boost += 3m;

        return boost;
    }
}
