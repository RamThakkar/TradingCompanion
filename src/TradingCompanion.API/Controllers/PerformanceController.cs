using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for performance metrics and setup accuracy.
/// </summary>
[Route("api/[controller]")]
public class PerformanceController : BaseApiController
{
    private readonly IPerformanceService _performanceService;

    public PerformanceController(IPerformanceService performanceService)
    {
        _performanceService = performanceService;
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
}
