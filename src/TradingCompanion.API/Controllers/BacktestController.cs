using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Core.Backtesting;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;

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

    public BacktestController(
        BacktestEngine backtestEngine,
        IUnitOfWork unitOfWork,
        ILogger<BacktestController> logger)
    {
        _backtestEngine = backtestEngine;
        _unitOfWork = unitOfWork;
        _logger = logger;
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
}

/// <summary>
/// Request model for running a backtest.
/// </summary>
public class RunBacktestRequest
{
    public string? Symbol { get; set; } = "NIFTY";
    public int DaysBack { get; set; } = 180;
}
