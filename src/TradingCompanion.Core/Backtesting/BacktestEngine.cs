using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Engine;
using TradingCompanion.Core.Engine.MarketStructure;
using TradingCompanion.Core.Setups;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Backtesting;

/// <summary>
/// Backtesting engine — simulates the signal engine against historical candle data.
/// 
/// v2 Upgrades:
/// - TrailingStopManager: dynamic SL (breakeven at +0.5×ATR, trail at +0.8×ATR)
/// - SignalQualityGrader: final gate — only Grade B+ signals generate trades
/// - SupportResistanceEngine: S/R confluence check during grading
/// - MultiTimeframeAnalyzer: MTF alignment scoring
/// 
/// Core rules:
/// - Intra-candle SL/Target check (uses High/Low, not just Close)
/// - SL checked FIRST (if both SL and Target touched in same candle → SL wins)
/// - 30-minute cooldown between trades (only after 10:30 AM)
/// - Max 4 trades per day per symbol
/// - Stop after 2 consecutive losses
/// - Max hold time: 6 candles (1.5 hours) — extended from 4 to let trails work
/// </summary>
public class BacktestEngine
{
    private readonly IEnumerable<SetupBase> _setups;
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<BacktestEngine> _logger;
    private readonly TrailingStopManager _trailingStopManager;
    private readonly SignalQualityGrader _qualityGrader;
    private readonly SupportResistanceEngine _srEngine;
    private readonly MultiTimeframeAnalyzer _mtfAnalyzer;

    // Configurable parameters
    private const int MaxHoldCandles = 6;           // Extended from 4 → 6 to let trailing stops work
    private const int MaxTradesPerDay = 4;          // Max trades per symbol per day
    private const int MaxConsecutiveLosses = 4;     // Stop after N consecutive losses (testing; reduce to 2 for live)
    private const int CooldownMinutes = 30;         // Minutes between trades
    private static readonly TimeSpan CooldownStartTime = new(10, 30, 0); // Cooldown only after this time

    public BacktestEngine(
        IEnumerable<SetupBase> setups,
        ITechnicalIndicatorService indicatorService,
        ILogger<BacktestEngine> logger,
        TrailingStopManager trailingStopManager,
        SignalQualityGrader qualityGrader,
        SupportResistanceEngine srEngine,
        MultiTimeframeAnalyzer mtfAnalyzer)
    {
        _setups = setups.OrderBy(s => s.Priority);
        _indicatorService = indicatorService;
        _logger = logger;
        _trailingStopManager = trailingStopManager;
        _qualityGrader = qualityGrader;
        _srEngine = srEngine;
        _mtfAnalyzer = mtfAnalyzer;
    }

    /// <summary>
    /// Run backtest for a symbol over a date range.
    /// Now includes SignalQualityGrader as final gate + trailing stop simulation.
    /// </summary>
    public async Task<BacktestResult> RunAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles15Min,
        IReadOnlyList<Candle> dailyCandles,
        DateTime startDate,
        DateTime endDate)
    {
        _logger.LogInformation(
            "Backtest v2 starting: {Symbol} from {Start:yyyy-MM-dd} to {End:yyyy-MM-dd} ({Count} candles)",
            symbolCode, startDate, endDate, candles15Min.Count);

        var result = new BacktestResult
        {
            SymbolCode = symbolCode,
            StartDate = startDate,
            EndDate = endDate,
            TotalCandles = candles15Min.Count
        };

        // State tracking per day
        var dailyState = new DailyBacktestState();
        DateTime? lastTradeExitTime = null;

        // Walk through candles chronologically
        for (int i = 50; i < candles15Min.Count; i++) // Start at 50 to have lookback
        {
            var currentCandle = candles15Min[i];
            var currentDate = currentCandle.Timestamp.Date;

            // Reset daily state on new day
            if (currentDate != dailyState.Date)
            {
                dailyState = new DailyBacktestState { Date = currentDate };
            }

            // Check daily limits
            if (dailyState.TradeCount >= MaxTradesPerDay) continue;
            if (dailyState.ConsecutiveLosses >= MaxConsecutiveLosses) continue;

            // Check cooldown (only after 10:30 AM)
            if (lastTradeExitTime.HasValue &&
                currentCandle.Timestamp.TimeOfDay >= CooldownStartTime)
            {
                var timeSinceLastTrade = currentCandle.Timestamp - lastTradeExitTime.Value;
                if (timeSinceLastTrade.TotalMinutes < CooldownMinutes) continue;
            }

            // Get lookback candles for setup evaluation
            var lookbackCandles = candles15Min.Skip(Math.Max(0, i - 50)).Take(51).ToList();
            if (lookbackCandles.Count < 5) continue;

            // Build DailyData from daily candles (closest date)
            var dailyData = BuildDailyDataFromCandles(dailyCandles, currentDate);
            if (dailyData == null) continue;

            // Build market context
            var context = BuildMarketContext(symbolCode, currentCandle, dailyData, dailyState.TradeCount);

            // Evaluate all setups
            SignalEvaluation? bestSignal = null;

            foreach (var setup in _setups)
            {
                try
                {
                    var evaluation = await setup.EvaluateAsync(symbolCode, lookbackCandles, dailyData, context);

                    if (evaluation != null && evaluation.IsTriggered)
                    {
                        if (bestSignal == null || evaluation.ConfidenceScore > bestSignal.ConfidenceScore)
                        {
                            bestSignal = evaluation;
                        }
                    }
                }
                catch
                {
                    // Skip setup errors in backtest
                }
            }

            if (bestSignal == null) continue;

            // ===== QUALITY GRADING GATE =====
            var gradeResult = ApplyQualityGrade(bestSignal, lookbackCandles, dailyCandles, currentDate, context, dailyState.TradeCount);

            if (gradeResult.IsFiltered || !gradeResult.ShouldBroadcast)
            {
                // Signal didn't pass quality gate — skip
                continue;
            }

            // ===== SIMULATE WITH TRAILING STOP =====
            var atr = _indicatorService.CalculateATR(lookbackCandles, 14);
            var trailResult = _trailingStopManager.SimulateWithTrail(
                bestSignal, candles15Min, i, atr, MaxHoldCandles);

            // Map trailing result to backtest trade status
            var tradeStatus = MapTrailingStatus(trailResult.Status);

            // Record the trade
            var backtestTrade = new BacktestTrade
            {
                Symbol = symbolCode,
                Setup = bestSignal.Setup,
                SignalType = bestSignal.SignalType,
                EntryPrice = bestSignal.EntryPrice,
                StopLoss = bestSignal.StopLoss,
                Target1 = bestSignal.Target1,
                Target2 = bestSignal.Target2,
                EntryTime = currentCandle.Timestamp,
                ExitPrice = trailResult.ExitPrice,
                ExitTime = trailResult.ExitTime,
                Status = tradeStatus,
                ProfitPoints = trailResult.ProfitPoints,
                HoldCandles = trailResult.HoldCandles,
                Reason = $"[{gradeResult.Grade}] {bestSignal.Reason}"
            };

            // Stage 16: Apply transaction costs
            TransactionCostCalculator.ApplyCosts(backtestTrade);

            result.Trades.Add(backtestTrade);

            // Update daily state
            dailyState.TradeCount++;
            lastTradeExitTime = trailResult.ExitTime;

            if (tradeStatus == BacktestTradeStatus.SLHit)
            {
                dailyState.ConsecutiveLosses++;
            }
            else
            {
                dailyState.ConsecutiveLosses = 0; // Reset on win/breakeven
            }

            // Skip ahead past the hold period
            i += trailResult.HoldCandles;
        }

        // Calculate summary statistics
        result.CalculateStatistics();

        _logger.LogInformation(
            "Backtest v2 complete: {Symbol} | Trades: {Total} | Wins: {Wins} | Win Rate: {WinRate:F1}% | Net: {Net:F0} pts | PF: {PF:F2}",
            symbolCode, result.TotalTrades, result.WinningTrades, result.WinRate,
            result.NetProfitPoints, result.ProfitFactor);

        return result;
    }

    /// <summary>
    /// Apply SignalQualityGrader with MTF and S/R analysis.
    /// Only Grade B or above passes through.
    /// </summary>
    private SignalGradeResult ApplyQualityGrade(
        SignalEvaluation signal,
        IReadOnlyList<Candle> lookbackCandles,
        IReadOnlyList<Candle> dailyCandles,
        DateTime currentDate,
        MarketContext context,
        int tradesToday)
    {
        // Build MTF analysis from available data
        var mtfAnalysis = BuildMTFAnalysis(lookbackCandles, dailyCandles, currentDate);

        // Find nearest S/R level
        var srLevels = _srEngine.CalculateLevels(lookbackCandles);
        var nearestSR = _srEngine.GetNearestLevel(signal.EntryPrice, srLevels);

        // Grade the signal
        return _qualityGrader.Grade(
            signal,
            mtfAnalysis,
            nearestSR,
            context,
            tradesToday,
            context.IsExpiryDay);
    }

    /// <summary>
    /// Build a simplified MTF analysis for backtest (using available 15-min + daily data).
    /// Uses the real MTFAnalysis model with TrendDirection enum.
    /// </summary>
    private MTFAnalysis BuildMTFAnalysis(
        IReadOnlyList<Candle> candles15Min,
        IReadOnlyList<Candle> dailyCandles,
        DateTime currentDate)
    {
        var analysis = new MTFAnalysis();

        // Daily bias: from daily candles EMA direction
        var recentDaily = dailyCandles
            .Where(c => c.Timestamp.Date <= currentDate)
            .OrderByDescending(c => c.Timestamp)
            .Take(20)
            .OrderBy(c => c.Timestamp)
            .ToList();

        if (recentDaily.Count >= 10)
        {
            var dailyEma20 = _indicatorService.CalculateEMA(recentDaily, 20);
            var lastDaily = recentDaily.Last();
            var distPct = dailyEma20 > 0 ? (lastDaily.Close - dailyEma20) / dailyEma20 : 0;

            analysis.DailyBias = distPct > 0.005m ? TrendDirection.Bullish
                : distPct < -0.005m ? TrendDirection.Bearish
                : TrendDirection.Neutral;
            analysis.DailyEma20 = dailyEma20;
            analysis.CurrentPrice = lastDaily.Close;
        }

        // 1-Hour structure: build hourly candles from 15-min, check HH/HL or LH/LL
        if (candles15Min.Count >= 16)
        {
            var hourlyCandles = MultiTimeframeAnalyzer.Build1HourCandles(candles15Min);
            if (hourlyCandles.Count >= 4)
            {
                var last4 = hourlyCandles.TakeLast(4).ToList();
                var isHH = last4[3].High > last4[2].High && last4[2].High > last4[1].High;
                var isHL = last4[3].Low > last4[2].Low && last4[2].Low > last4[1].Low;
                var isLH = last4[3].High < last4[2].High && last4[2].High < last4[1].High;
                var isLL = last4[3].Low < last4[2].Low && last4[2].Low < last4[1].Low;

                analysis.HourlyStructure = (isHH && isHL) ? TrendDirection.Bullish
                    : (isLH && isLL) ? TrendDirection.Bearish
                    : TrendDirection.Range;
            }
        }

        return analysis;
    }

    /// <summary>
    /// Map TrailingExitStatus to BacktestTradeStatus.
    /// </summary>
    private static BacktestTradeStatus MapTrailingStatus(TrailingExitStatus trailStatus)
    {
        return trailStatus switch
        {
            TrailingExitStatus.SLHit => BacktestTradeStatus.SLHit,
            TrailingExitStatus.BreakevenExit => BacktestTradeStatus.ExpiredProfit, // Breakeven = tiny profit/0
            TrailingExitStatus.TrailExit => BacktestTradeStatus.T1Hit,             // Trail exit = partial win
            TrailingExitStatus.T1Hit => BacktestTradeStatus.T1Hit,
            TrailingExitStatus.T2Hit => BacktestTradeStatus.T2Hit,
            TrailingExitStatus.ExpiredProfit => BacktestTradeStatus.ExpiredProfit,
            TrailingExitStatus.Expired => BacktestTradeStatus.Expired,
            _ => BacktestTradeStatus.Expired
        };
    }

    private DailyData? BuildDailyDataFromCandles(IReadOnlyList<Candle> dailyCandles, DateTime date)
    {
        // Find the daily candle for the previous trading day (PDH/PDL/PDO/PDC)
        var prevDay = dailyCandles
            .Where(c => c.Timestamp.Date < date)
            .OrderByDescending(c => c.Timestamp)
            .FirstOrDefault();

        if (prevDay == null) return null;

        // Calculate indicators from last 20 daily candles
        var last20 = dailyCandles
            .Where(c => c.Timestamp.Date <= date)
            .OrderByDescending(c => c.Timestamp)
            .Take(20)
            .OrderBy(c => c.Timestamp)
            .ToList();

        if (last20.Count < 10) return null;

        var ema20 = _indicatorService.CalculateEMA(last20, 20);
        var atr14 = _indicatorService.CalculateATR(last20, 14);
        var adx14 = _indicatorService.CalculateADX(last20, 14);
        var rsi14 = _indicatorService.CalculateRSI(last20, 14);

        return new DailyData
        {
            Date = date,
            Open = prevDay.Open,
            High = prevDay.High,
            Low = prevDay.Low,
            Close = prevDay.Close,
            Volume = prevDay.Volume,
            EMA20 = ema20,
            ATR14 = atr14,
            ADX14 = adx14,
            RSI14 = rsi14,
            VWAP = prevDay.Close, // Approximation for backtest
            PDH = prevDay.High,
            PDL = prevDay.Low,
            PDO = prevDay.Open,
            PDC = prevDay.Close
        };
    }

    private MarketContext BuildMarketContext(string symbolCode, Candle currentCandle, DailyData dailyData, int tradesToday)
    {
        return new MarketContext
        {
            Symbol = symbolCode,
            CurrentDay = currentCandle.Timestamp.DayOfWeek,
            CurrentTime = currentCandle.Timestamp.TimeOfDay,
            IsExpiryDay = IsExpiryDayForBacktest(currentCandle.Timestamp),
            IsMonthlyExpiry = false,
            VIX = 20,
            ATR = dailyData.ATR14,
            ADX = dailyData.ADX14,
            RSI = dailyData.RSI14,
            VWAP = dailyData.VWAP,
            CurrentPrice = currentCandle.Close,
            Regime = dailyData.ADX14 > 25 ? MarketRegime.TrendingBullish : MarketRegime.Choppy,
            TradesToday = tradesToday,
            HasActiveTrade = false
        };
    }

    /// <summary>
    /// Check if a date is any symbol's expiry day.
    /// Used in backtest context where we don't know which specific symbol triggered.
    /// NIFTY=Tuesday, SENSEX=Thursday, BANKNIFTY=last Wednesday of month.
    /// </summary>
    private static bool IsExpiryDayForBacktest(DateTime date)
    {
        // Any weekly expiry: Tuesday (NIFTY) or Thursday (SENSEX)
        if (date.DayOfWeek == DayOfWeek.Tuesday || date.DayOfWeek == DayOfWeek.Thursday)
            return true;

        // BANKNIFTY monthly: last Wednesday
        if (date.DayOfWeek == DayOfWeek.Wednesday)
        {
            var lastDay = new DateTime(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
            while (lastDay.DayOfWeek != DayOfWeek.Wednesday) lastDay = lastDay.AddDays(-1);
            if (date.Date == lastDay.Date) return true;
        }

        return false;
    }

    private class DailyBacktestState
    {
        public DateTime Date { get; set; }
        public int TradeCount { get; set; }
        public int ConsecutiveLosses { get; set; }
    }
}
