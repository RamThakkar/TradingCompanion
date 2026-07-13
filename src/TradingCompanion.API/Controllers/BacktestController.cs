using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Core.Backtesting;
using TradingCompanion.Core.Engine;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for backtesting operations.
/// Run backtests against historical data to validate setup performance.
/// </summary>
[Route("api/[controller]")]
public class BacktestController : BaseApiController
{
    private readonly BacktestEngine _backtestEngine;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<BacktestController> _logger;
    private readonly SimpleSignalEngine _simpleEngine;
    private readonly ITechnicalIndicatorService _indicatorService;

    public BacktestController(
        BacktestEngine backtestEngine,
        IUnitOfWork unitOfWork,
        ILogger<BacktestController> logger,
        SimpleSignalEngine simpleEngine,
        ITechnicalIndicatorService indicatorService)
    {
        _backtestEngine = backtestEngine;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _simpleEngine = simpleEngine;
        _indicatorService = indicatorService;
    }

    /// <summary>
    /// Run a backtest for a symbol over a date range.
    /// Uses 15-min candles from the database.
    /// 
    /// Example: POST /api/backtest/run
    /// Body: { "symbol": "NIFTY", "daysBack": 180 }
    /// </summary>
    [HttpPost("run")]
    public async Task<IActionResult> RunBacktest([FromBody] RunBacktestRequest request)
    {
        var symbol = request.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request.DaysBack > 0 ? request.DaysBack : 180;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        _logger.LogInformation("Backtest requested: {Symbol} for last {Days} days", symbol, daysBack);

        // Load 15-min candles from database
        var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        if (candles15Min.Count < 100)
        {
            return Ok(new { Error = $"Not enough 15-min candles for {symbol}. Found: {candles15Min.Count}. Need at least 100." });
        }

        // Load daily candles for indicator calculation
        var dailyCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.Daily, startDate.AddDays(-60), endDate);

        // Run backtest
        var result = await _backtestEngine.RunAsync(symbol, candles15Min, dailyCandles, startDate, endDate);

        return Ok(result);
    }

    /// <summary>
    /// Run backtest for all symbols and return comparative results.
    /// </summary>
    [HttpPost("run-all")]
    public async Task<IActionResult> RunBacktestAll([FromBody] RunBacktestRequest? request = null)
    {
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 180;
        var symbols = new[] { "NIFTY", "BANKNIFTY", "SENSEX" };
        var results = new List<BacktestResult>();

        foreach (var symbol in symbols)
        {
            var endDate = DateTime.Now;
            var startDate = endDate.AddDays(-daysBack);

            var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
                symbol, TimeFrame.FifteenMinute, startDate, endDate);

            var dailyCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
                symbol, TimeFrame.Daily, startDate.AddDays(-60), endDate);

            if (candles15Min.Count >= 100)
            {
                var result = await _backtestEngine.RunAsync(symbol, candles15Min, dailyCandles, startDate, endDate);
                results.Add(result);
            }
        }

        return Ok(results);
    }
    /// <summary>
    /// Analyze historical data for Volatility Squeeze Breakout (scalp) patterns.
    /// Finds instances where market consolidated then exploded.
    /// Returns: win rate, best time of day, avg move size.
    /// 
    /// POST /api/backtest/analyze-scalp
    /// Body: { "symbol": "NIFTY", "daysBack": 365 }
    /// </summary>
    [HttpPost("analyze-scalp")]
    public async Task<IActionResult> AnalyzeScalpPattern([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 365;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        var candles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        if (candles.Count < 100)
            return Ok(new { Error = $"Not enough data. Found: {candles.Count} candles" });

        var analyzer = new TradingCompanion.Core.Backtesting.ScalpPatternAnalyzer(
            HttpContext.RequestServices.GetRequiredService<Domain.Interfaces.Services.ITechnicalIndicatorService>());

        var result = analyzer.AnalyzeSqueezeBreakouts(symbol, candles);

        return Ok(result);
    }

    /// <summary>
    /// Backtest the SIMPLE Signal Engine v2 (3 setups, refined for win rate).
    /// Engine handles dedup + EMA cap internally.
    /// 
    /// POST /api/backtest/simple
    /// Body: { "symbol": "NIFTY", "daysBack": 30 }
    /// </summary>
    [HttpPost("simple")]
    public async Task<IActionResult> RunSimpleBacktest([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 30;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        var candles5Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FiveMinute, startDate, endDate);
        var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);

        if (candles5Min.Count < 20 && candles15Min.Count < 20)
        {
            return Ok(new { Error = $"Not enough candles. 5-min: {candles5Min.Count}, 15-min: {candles15Min.Count}" });
        }

        // Dual timeframe: 5-min for morning (9:30-10:30), 15-min after 10:30
        // Merge into a single ordered list, picking the right TF per time window
        var morningCutoff = new TimeSpan(10, 30, 0);
        var allCandles = new List<(Candle candle, string tf)>();

        foreach (var c in candles5Min.Where(c => c.Timestamp.TimeOfDay < morningCutoff))
            allCandles.Add((c, "5-min"));
        foreach (var c in candles15Min.Where(c => c.Timestamp.TimeOfDay >= morningCutoff))
            allCandles.Add((c, "15-min"));

        allCandles = allCandles.OrderBy(x => x.candle.Timestamp).ToList();
        var candles = allCandles.Select(x => x.candle).ToList();
        var timeframe = $"5-min (morning) + 15-min (session)";

        // Reset engine trackers before backtest (isolated from live tracker)
        _simpleEngine.ResetTrackers();

        var signals = new List<object>();
        var wins = 0;
        var losses = 0;
        var totalProfit = 0m;
        var totalLoss = 0m;
        var tradesPerDay = new Dictionary<string, int>();
        var setupBreakdown = new Dictionary<string, (int wins, int losses, decimal pnl)>();

        for (int i = 10; i < candles.Count; i++)
        {
            var lookback = candles.Skip(Math.Max(0, i - 20)).Take(21).ToList();
            if (lookback.Count < 10) continue;

            var currentPrice = lookback.Last().Close;
            var signal = _simpleEngine.Evaluate(symbol, lookback, dailyData!, currentPrice);

            if (signal == null) continue;

            var dayKey = signal.Time.ToString("yyyy-MM-dd");
            if (!tradesPerDay.ContainsKey(dayKey)) tradesPerDay[dayKey] = 0;
            tradesPerDay[dayKey]++;

            // Simulate: check next 8 candles for SL or T1 hit
            var hit = "OPEN";
            var exitPrice = signal.Entry;
            var profitPts = 0m;

            for (int j = i + 1; j < Math.Min(i + 9, candles.Count); j++)
            {
                var next = candles[j];

                if (signal.Direction == SignalType.BuyCall)
                {
                    if (next.Low <= signal.StopLoss) { hit = "SL"; exitPrice = signal.StopLoss; break; }
                    if (next.High >= signal.Target1) { hit = "T1"; exitPrice = signal.Target1; break; }
                }
                else
                {
                    if (next.High >= signal.StopLoss) { hit = "SL"; exitPrice = signal.StopLoss; break; }
                    if (next.Low <= signal.Target1) { hit = "T1"; exitPrice = signal.Target1; break; }
                }
            }

            if (hit == "OPEN")
            {
                hit = "EXPIRED";
                exitPrice = candles[Math.Min(i + 8, candles.Count - 1)].Close;
            }

            profitPts = signal.Direction == SignalType.BuyCall
                ? exitPrice - signal.Entry
                : signal.Entry - exitPrice;

            if (profitPts > 0) { wins++; totalProfit += profitPts; }
            else { losses++; totalLoss += Math.Abs(profitPts); }

            // Per-setup breakdown
            var setupCat = signal.Setup.Contains("ORB") ? "ORB" : signal.Setup.Contains("EMA") ? "EMA Bounce" : "Range Breakout";
            if (!setupBreakdown.ContainsKey(setupCat)) setupBreakdown[setupCat] = (0, 0, 0m);
            var (sw, sl2, sp) = setupBreakdown[setupCat];
            setupBreakdown[setupCat] = profitPts > 0 ? (sw + 1, sl2, sp + profitPts) : (sw, sl2 + 1, sp - Math.Abs(profitPts));

            signals.Add(new
            {
                signal.Time,
                signal.Setup,
                Direction = signal.Direction.ToString(),
                signal.Entry,
                signal.StopLoss,
                signal.Target1,
                signal.Target2,
                signal.Confidence,
                signal.Grade,
                signal.WithTrend,
                signal.RiskReward,
                signal.Reason,
                Exit = exitPrice,
                ProfitPts = Math.Round(profitPts, 2),
                Result = hit
            });

            i += 4; // Skip ahead (give trade room)
        }

        var netPts = totalProfit - totalLoss;
        var winRate = (wins + losses) > 0 ? (decimal)wins / (wins + losses) * 100 : 0;

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} days",
            Timeframe = timeframe,
            TotalCandles = candles.Count,
            TotalSignals = signals.Count,
            Wins = wins,
            Losses = losses,
            WinRate = Math.Round(winRate, 1),
            TotalProfit = Math.Round(totalProfit, 2),
            TotalLoss = Math.Round(totalLoss, 2),
            NetPnL = Math.Round(netPts, 2),
            ProfitFactor = totalLoss > 0 ? Math.Round(totalProfit / totalLoss, 2) : 0,
            AvgWin = wins > 0 ? Math.Round(totalProfit / wins, 2) : 0,
            AvgLoss = losses > 0 ? Math.Round(totalLoss / losses, 2) : 0,
            TradingDays = tradesPerDay.Count,
            AvgTradesPerDay = tradesPerDay.Count > 0 ? Math.Round((decimal)signals.Count / tradesPerDay.Count, 1) : 0,
            SetupBreakdown = setupBreakdown.Select(kv => new
            {
                Setup = kv.Key,
                Wins = kv.Value.wins,
                Losses = kv.Value.losses,
                WinRate = (kv.Value.wins + kv.Value.losses) > 0
                    ? Math.Round((decimal)kv.Value.wins / (kv.Value.wins + kv.Value.losses) * 100, 1) : 0,
                NetPnL = Math.Round(kv.Value.pnl, 2)
            }),
            Signals = signals
        });
    }
}

/// <summary>
/// Request model for running a backtest.
/// </summary>
public class RunBacktestRequest
{
    public string? Symbol { get; set; } = "NIFTY";
    public int DaysBack { get; set; } = 180;
}
