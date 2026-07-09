using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Setups;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Backtesting;

/// <summary>
/// Backtesting engine — simulates the signal engine against historical candle data.
/// 
/// Key rules:
/// - Intra-candle SL/Target check (uses High/Low, not just Close)
/// - SL checked FIRST (if both SL and Target touched in same candle → SL wins)
/// - 30-minute cooldown between trades (only after 10:30 AM)
/// - Max 4 trades per day per symbol
/// - Stop after 2 consecutive losses
/// - Max hold time: 4 candles (1 hour)
/// </summary>
public class BacktestEngine
{
    private readonly IEnumerable<SetupBase> _setups;
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<BacktestEngine> _logger;

    // Configurable parameters
    private const int MaxHoldCandles = 4;           // Exit after 4 candles if no SL/T hit
    private const int MaxTradesPerDay = 4;          // Max trades per symbol per day
    private const int MaxConsecutiveLosses = 2;     // Stop after N consecutive losses
    private const int CooldownMinutes = 30;         // Minutes between trades
    private static readonly TimeSpan CooldownStartTime = new(10, 30, 0); // Cooldown only after this time

    public BacktestEngine(
        IEnumerable<SetupBase> setups,
        ITechnicalIndicatorService indicatorService,
        ILogger<BacktestEngine> logger)
    {
        _setups = setups.OrderBy(s => s.Priority);
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Run backtest for a symbol over a date range.
    /// </summary>
    public async Task<BacktestResult> RunAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles15Min,
        IReadOnlyList<Candle> dailyCandles,
        DateTime startDate,
        DateTime endDate)
    {
        _logger.LogInformation("Backtest starting: {Symbol} from {Start:yyyy-MM-dd} to {End:yyyy-MM-dd} ({Count} candles)",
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
            var context = BuildMarketContext(symbolCode, currentCandle, dailyData);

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

            // Simulate the trade outcome using NEXT candles (intra-candle check)
            var tradeResult = SimulateTradeOutcome(bestSignal, candles15Min, i);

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
                ExitPrice = tradeResult.ExitPrice,
                ExitTime = tradeResult.ExitTime,
                Status = tradeResult.Status,
                ProfitPoints = tradeResult.ProfitPoints,
                HoldCandles = tradeResult.HoldCandles,
                Reason = bestSignal.Reason
            };

            result.Trades.Add(backtestTrade);

            // Update daily state
            dailyState.TradeCount++;
            lastTradeExitTime = tradeResult.ExitTime;

            if (tradeResult.Status == BacktestTradeStatus.SLHit)
            {
                dailyState.ConsecutiveLosses++;
            }
            else
            {
                dailyState.ConsecutiveLosses = 0; // Reset on win
            }

            // Skip ahead past the hold period (can't take another trade during this one)
            i += tradeResult.HoldCandles;
        }

        // Calculate summary statistics
        result.CalculateStatistics();

        _logger.LogInformation(
            "Backtest complete: {Symbol} | Trades: {Total} | Wins: {Wins} | Win Rate: {WinRate:F1}% | Profit: {Profit:F0} pts",
            symbolCode, result.TotalTrades, result.WinningTrades, result.WinRate, result.TotalProfitPoints);

        return result;
    }

    /// <summary>
    /// Simulate trade outcome by checking NEXT candles' High/Low against SL and Targets.
    /// 
    /// CRITICAL RULE: SL is checked FIRST.
    /// If both SL and Target are touched within the same candle, SL wins
    /// (in real market, adverse moves happen faster due to panic).
    /// </summary>
    private TradeOutcome SimulateTradeOutcome(
        SignalEvaluation signal,
        IReadOnlyList<Candle> allCandles,
        int entryIndex)
    {
        var isLong = signal.SignalType == SignalType.BuyCall;
        var outcome = new TradeOutcome
        {
            ExitTime = allCandles[entryIndex].Timestamp,
            ExitPrice = signal.EntryPrice,
            Status = BacktestTradeStatus.Expired,
            HoldCandles = 0
        };

        // Check next N candles
        for (int j = 1; j <= MaxHoldCandles; j++)
        {
            var idx = entryIndex + j;
            if (idx >= allCandles.Count) break;

            var candle = allCandles[idx];
            outcome.HoldCandles = j;

            if (isLong)
            {
                // LONG: SL checked first (candle Low touches SL)
                if (candle.Low <= signal.StopLoss)
                {
                    outcome.Status = BacktestTradeStatus.SLHit;
                    outcome.ExitPrice = signal.StopLoss;
                    outcome.ExitTime = candle.Timestamp;
                    outcome.ProfitPoints = signal.StopLoss - signal.EntryPrice; // Negative
                    return outcome;
                }

                // T2 check (full target)
                if (candle.High >= signal.Target2)
                {
                    outcome.Status = BacktestTradeStatus.T2Hit;
                    outcome.ExitPrice = signal.Target2;
                    outcome.ExitTime = candle.Timestamp;
                    outcome.ProfitPoints = signal.Target2 - signal.EntryPrice;
                    return outcome;
                }

                // T1 check (partial target)
                if (candle.High >= signal.Target1)
                {
                    outcome.Status = BacktestTradeStatus.T1Hit;
                    outcome.ExitPrice = signal.Target1;
                    outcome.ExitTime = candle.Timestamp;
                    outcome.ProfitPoints = signal.Target1 - signal.EntryPrice;
                    return outcome;
                }
            }
            else
            {
                // SHORT: SL checked first (candle High touches SL)
                if (candle.High >= signal.StopLoss)
                {
                    outcome.Status = BacktestTradeStatus.SLHit;
                    outcome.ExitPrice = signal.StopLoss;
                    outcome.ExitTime = candle.Timestamp;
                    outcome.ProfitPoints = signal.EntryPrice - signal.StopLoss; // Negative
                    return outcome;
                }

                // T2 check
                if (candle.Low <= signal.Target2)
                {
                    outcome.Status = BacktestTradeStatus.T2Hit;
                    outcome.ExitPrice = signal.Target2;
                    outcome.ExitTime = candle.Timestamp;
                    outcome.ProfitPoints = signal.EntryPrice - signal.Target2;
                    return outcome;
                }

                // T1 check
                if (candle.Low <= signal.Target1)
                {
                    outcome.Status = BacktestTradeStatus.T1Hit;
                    outcome.ExitPrice = signal.Target1;
                    outcome.ExitTime = candle.Timestamp;
                    outcome.ProfitPoints = signal.EntryPrice - signal.Target1;
                    return outcome;
                }
            }
        }

        // Max hold time reached — exit at last candle close
        var lastIdx = Math.Min(entryIndex + MaxHoldCandles, allCandles.Count - 1);
        var lastCandle = allCandles[lastIdx];
        outcome.ExitPrice = lastCandle.Close;
        outcome.ExitTime = lastCandle.Timestamp;
        outcome.ProfitPoints = isLong
            ? lastCandle.Close - signal.EntryPrice
            : signal.EntryPrice - lastCandle.Close;
        outcome.Status = outcome.ProfitPoints >= 0
            ? BacktestTradeStatus.ExpiredProfit
            : BacktestTradeStatus.Expired;

        return outcome;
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

    private MarketContext BuildMarketContext(string symbolCode, Candle currentCandle, DailyData dailyData)
    {
        return new MarketContext
        {
            Symbol = symbolCode,
            CurrentDay = currentCandle.Timestamp.DayOfWeek,
            IsExpiryDay = currentCandle.Timestamp.DayOfWeek == DayOfWeek.Thursday,
            IsMonthlyExpiry = false, // Simplified for backtest
            VIX = 20, // Default for backtest (no historical VIX data per candle)
            ATR = dailyData.ATR14,
            ADX = dailyData.ADX14,
            RSI = dailyData.RSI14,
            VWAP = dailyData.VWAP,
            CurrentPrice = currentCandle.Close,
            Regime = dailyData.ADX14 > 25 ? MarketRegime.TrendingBullish : MarketRegime.Choppy,
            TradesToday = 0,
            HasActiveTrade = false
        };
    }

    private class DailyBacktestState
    {
        public DateTime Date { get; set; }
        public int TradeCount { get; set; }
        public int ConsecutiveLosses { get; set; }
    }

    private class TradeOutcome
    {
        public BacktestTradeStatus Status { get; set; }
        public decimal ExitPrice { get; set; }
        public DateTime ExitTime { get; set; }
        public decimal ProfitPoints { get; set; }
        public int HoldCandles { get; set; }
    }
}
