using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for performance metrics and setup accuracy.
/// </summary>
[Route("api/[controller]")]
public class PerformanceController : BaseApiController
{
    private readonly IPerformanceService _performanceService;
    private readonly IUnitOfWork _unitOfWork;

    public PerformanceController(
        IPerformanceService performanceService,
        IUnitOfWork unitOfWork)
    {
        _performanceService = performanceService;
        _unitOfWork = unitOfWork;
    }

    /// <summary>Get today's performance for a symbol.</summary>
    [HttpGet("today/{symbol}")]
    public async Task<IActionResult> GetTodayPerformance(string symbol)
    {
        var performance = await _performanceService.GetTodayPerformanceAsync(symbol.ToUpper());
        return Ok(performance);
    }

    /// <summary>Get weekly performance for a symbol.</summary>
    [HttpGet("week/{symbol}")]
    public async Task<IActionResult> GetWeekPerformance(string symbol)
    {
        var performance = await _performanceService.GetWeekPerformanceAsync(symbol.ToUpper());
        return Ok(performance);
    }

    /// <summary>Get monthly performance for a symbol.</summary>
    [HttpGet("month/{symbol}")]
    public async Task<IActionResult> GetMonthPerformance(string symbol)
    {
        var performance = await _performanceService.GetMonthPerformanceAsync(symbol.ToUpper());
        return Ok(performance);
    }

    /// <summary>Get performance history for a date range.</summary>
    [HttpGet("history/{symbol}")]
    public async Task<IActionResult> GetPerformanceHistory(string symbol, [FromQuery] int days = 30)
    {
        var endDate = DateTime.UtcNow.Date;
        var startDate = endDate.AddDays(-days);
        var history = await _performanceService.GetPerformanceHistoryAsync(symbol.ToUpper(), startDate, endDate);
        return Ok(history);
    }

    /// <summary>Get accuracy metrics for all setups.</summary>
    [HttpGet("accuracy")]
    public async Task<IActionResult> GetSetupAccuracy()
    {
        var accuracy = await _performanceService.GetAllSetupAccuracyAsync();
        return Ok(accuracy);
    }

    /// <summary>Get accuracy for a specific setup with configurable window.</summary>
    [HttpGet("accuracy/{setupType}")]
    public async Task<IActionResult> GetSetupAccuracy(string setupType, [FromQuery] int windowMonths = 6)
    {
        var accuracy = await _performanceService.GetSetupAccuracyAsync(setupType, windowMonths);
        return Ok(accuracy);
    }

    /// <summary>
    /// Get signal history with results (for performance.html page).
    /// Returns all signals with entry, exit, P&L, grade, setup info.
    /// 
    /// GET /api/performance/signals?days=7&symbol=ALL
    /// </summary>
    [HttpGet("signals")]
    public async Task<IActionResult> GetSignalHistory([FromQuery] int days = 1, [FromQuery] string symbol = "ALL")
    {
        var startDate = DateTime.UtcNow.AddDays(-days);
        var endDate = DateTime.UtcNow;

        var signals = await _unitOfWork.SignalRepository.GetSignalsWithResultsAsync(startDate, endDate);

        // Filter by symbol if not "ALL"
        if (symbol != "ALL" && !string.IsNullOrEmpty(symbol))
        {
            signals = signals.Where(s => s.Symbol?.Code == symbol.ToUpper()).ToList();
        }

        var result = signals.Select(s => new
        {
            s.Id,
            Symbol = s.Symbol?.Code ?? "UNKNOWN",
            SignalType = s.SignalType.ToString(),
            Direction = s.SignalType == SignalType.BuyCall ? "BuyCall" : "BuyPut",
            Setup = s.Setup.ToString(),
            SetupName = FormatSetupName(s.Setup),
            Grade = s.ConfidenceScore >= 80 ? "A+" : s.ConfidenceScore >= 70 ? "A" : "B",
            s.EntryPrice,
            s.StopLoss,
            s.Target1,
            s.Target2,
            ExitPrice = s.ExitPrice ?? 0m,
            ProfitPoints = s.ProfitPoints ?? 0m,
            s.ConfidenceScore,
            s.ProbabilityScore,
            s.RiskRewardRatio,
            s.Reason,
            Status = s.IsTaken ? (s.ProfitPoints > 0 ? "Win" : s.ProfitPoints < 0 ? "Loss" : "Breakeven") : "Open",
            GeneratedAt = s.GeneratedAt,
            s.IsRecommended
        }).OrderByDescending(s => s.GeneratedAt).ToList();

        return Ok(result);
    }

    private static string FormatSetupName(SetupType setup)
    {
        return setup.ToString()
            .Replace("Setup", "")
            .Replace("_", " — ");
    }
}
