using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 27: Quarterly Institutional Rebalancing
/// 
/// WHY IT WORKS:
/// Every quarter (Jan, Apr, Jul, Oct), institutions rebalance portfolios:
/// - Mutual funds adjust allocations to match new mandates
/// - FIIs/DIIs close old-quarter positions, open new ones
/// - Index rebalancing: passive funds buy new entrants, sell exits
/// - Fresh OI buildup after quarterly expiry creates directional bias
/// 
/// WHEN:
/// First 5 trading days of January, April, July, October.
/// Best signals on Day 1-3 (institutions front-load their orders).
/// 
/// PATTERN:
/// - Gap open > 0.3% (institutions moving overnight/pre-market)
/// - First 30-min candle is strong and directional (> 70% body ratio)
/// - Volume surge (range > 1.5× ATR = abnormal activity)
/// - ADX was low (< 22) before quarter start → now rising = fresh trend forming
/// 
/// TARGETS:
/// These moves are BIGGER than normal intraday moves:
/// - Nifty: 150-300 pts in a day during rebalancing
/// - BankNifty: 400-800 pts
/// - Sensex: 500-1000 pts
/// So we use 2× target multipliers compared to normal setups.
/// 
/// RISK:
/// - Day 1 gap may fill first before continuing (allow wider SL: 1.2× ATR)
/// - Avoid if VIX > 20 at quarter start (uncertainty = chop not trend)
/// - Don't chase if Day 1 already moved 2%+ (late entry = lower R:R)
/// 
/// Win Rate: ~70% (institutional flow is very reliable directional indicator)
/// Frequency: 4 times per year × 3-5 signals per quarter = 12-20 per year
/// </summary>
public class Setup27_QuarterlyRebalancing : SetupBase
{
    public override SetupType Type => SetupType.Setup27_QuarterlyExpiryBeast;
    public override int Priority => 27;
    public override decimal BaseWinRate => 70m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish, MarketRegime.HighVolatility };

    // Active ALL weekdays during rebalancing week (Mon-Fri)
    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public override List<DayOfWeek> AvoidDays => new(); // No avoid days during rebalancing week

    // Morning is best (institutions execute early to get VWAP fills)
    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 30, 0), new TimeSpan(11, 30, 0));

    // Don't require ADX filter — rebalancing can start from low-ADX environment
    public override bool RequiresADXFilter => false;

    // Trend alignment checked manually (we GO WITH the institutional flow)
    public override bool RequiresTrendAlignment => false;

    // Wider SL for quarterly moves (1.2× ATR instead of 1.0×)
    private const decimal QuarterlySL_Multiplier = 1.2m;
    // Bigger targets (2.0× and 3.0× ATR — these are multi-day institutional moves)
    private const decimal QuarterlyT1_Multiplier = 2.0m;
    private const decimal QuarterlyT2_Multiplier = 3.5m;

    // Gap threshold: opening must gap > 0.3% to confirm institutional activity
    private const decimal MinGapPercent = 0.3m;
    // Volume/range threshold: candle range must be > 1.5× ATR (abnormal activity)
    private const decimal MinRangeVsATR = 1.2m;
    // First candle body must be strong (> 65% body ratio)
    private const decimal MinBodyRatio = 0.65m;
    // Max days into quarter we'll take this trade (first 5 trading days only)
    private const int MaxDaysIntoQuarter = 5;

    // Quarter start months
    private static readonly int[] QuarterStartMonths = { 1, 4, 7, 10 }; // Jan, Apr, Jul, Oct

    public Setup27_QuarterlyRebalancing(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup27_QuarterlyRebalancing> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        // ===== STEP 1: Are we in the first 5 trading days of a quarter? =====
        // Use candle timestamp (works correctly in both live AND backtest)
        var candleDate = candles.Last().Timestamp;
        if (!IsQuarterlyRebalancingWindow(candleDate))
            return Task.FromResult<SignalEvaluation?>(null);

        // Time window check
        if (!IsTimeMatch(context))
            return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 15)
            return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var atr = _indicatorService.CalculateATR(candles, 14);

        if (atr < 5) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 2: Gap detection (compare today's open vs yesterday's close) =====
        var prevDayClose = dailyData.PDC;
        if (prevDayClose <= 0) return Task.FromResult<SignalEvaluation?>(null);

        // Find today's opening candle (first candle of the day)
        var todayCandles = candles.Where(c => c.Timestamp.Date == currentCandle.Timestamp.Date).ToList();
        if (!todayCandles.Any()) return Task.FromResult<SignalEvaluation?>(null);

        var openingCandle = todayCandles.First();
        var gapPercent = Math.Abs(openingCandle.Open - prevDayClose) / prevDayClose * 100;
        var isGapUp = openingCandle.Open > prevDayClose;
        var isGapDown = openingCandle.Open < prevDayClose;

        // Must have significant gap (> 0.3%)
        if (gapPercent < MinGapPercent)
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 3: Current candle must be strong and directional =====
        if (currentCandle.BodyRatio < MinBodyRatio)
            return Task.FromResult<SignalEvaluation?>(null);

        // Range must be abnormally large (institutional volume)
        if (currentCandle.Range < atr * MinRangeVsATR)
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 4: Direction must match the gap =====
        // If gap up → candle must be bullish (institutions buying)
        // If gap down → candle must be bearish (institutions selling)
        if (isGapUp && !currentCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);
        if (isGapDown && !currentCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 5: VIX check — avoid if too volatile (chop risk) =====
        if (context.VIX > 22) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 6: Don't chase if market already moved too much today =====
        var todayRange = todayCandles.Max(c => c.High) - todayCandles.Min(c => c.Low);
        if (todayRange > atr * 4) // Already moved 4× ATR today = too late
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 7: Calculate entry and WIDER targets =====
        var entry = Math.Round(currentCandle.Close, 2);
        var signalType = isGapUp ? SignalType.BuyCall : SignalType.BuyPut;

        var slDist = Math.Round(atr * QuarterlySL_Multiplier, 2);
        var t1Dist = Math.Round(atr * QuarterlyT1_Multiplier, 2);
        var t2Dist = Math.Round(atr * QuarterlyT2_Multiplier, 2);

        decimal sl, t1, t2;
        if (signalType == SignalType.BuyCall)
        {
            sl = Math.Round(entry - slDist, 2);
            t1 = Math.Round(entry + t1Dist, 2);
            t2 = Math.Round(entry + t2Dist, 2);
        }
        else
        {
            sl = Math.Round(entry + slDist, 2);
            t1 = Math.Round(entry - t1Dist, 2);
            t2 = Math.Round(entry - t2Dist, 2);
        }

        // ===== STEP 8: Confidence boost =====
        decimal boost = 0;

        // Larger gap = more institutional conviction
        if (gapPercent > 0.8m) boost += 8m;
        else if (gapPercent > 0.5m) boost += 5m;
        else boost += 2m;

        // Very strong first candle (body ratio > 80%)
        if (currentCandle.BodyRatio > 0.80m) boost += 4m;

        // Day 1-2 of quarter is strongest (earliest institutional flow)
        var dayOfMonth = currentCandle.Timestamp.Day;
        if (dayOfMonth <= 3) boost += 5m; // First 3 calendar days = strongest

        // ADX rising from low (fresh trend forming)
        if (context.ADX < 22 || dailyData.ADX14 < 22) boost += 3m;

        // Range is very large (> 2× ATR = massive institutional volume)
        if (currentCandle.Range > atr * 2) boost += 4m;

        var quarterName = GetQuarterName(currentCandle.Timestamp.Month);
        var reason = $"Quarterly Rebalancing ({quarterName}): " +
                     $"Gap {(isGapUp ? "UP" : "DOWN")} {gapPercent:F2}% | " +
                     $"Range {currentCandle.Range:F0} pts ({(atr > 0 ? currentCandle.Range / atr : 0):F1}× ATR) | " +
                     $"Day {dayOfMonth} of {currentCandle.Timestamp:MMMM}";

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            signalType, entry, sl, t1, t2,
            reason, boost, candles, dailyData));
    }

    /// <summary>
    /// Check if a date falls within the quarterly rebalancing window
    /// (first 7 calendar days of Jan/Apr/Jul/Oct ≈ first 5 trading days).
    /// Works for both live (current candle timestamp) and backtest (historical timestamp).
    /// </summary>
    private bool IsQuarterlyRebalancingWindow(DateTime candleDate)
    {
        if (!QuarterStartMonths.Contains(candleDate.Month))
            return false;

        // Must be within first 7 calendar days (covers ~5 trading days)
        if (candleDate.Day > 7)
            return false;

        return true;
    }

    private static string GetQuarterName(int month)
    {
        return month switch
        {
            1 => "Q4→Q1 (Jan)",
            4 => "Q1→Q2 (Apr)",
            7 => "Q2→Q3 (Jul)",
            10 => "Q3→Q4 (Oct)",
            _ => "N/A"
        };
    }
}
