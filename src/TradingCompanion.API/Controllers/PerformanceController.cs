using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for performance metrics
/// </summary>
[Route("api/[controller]")]
public class PerformanceController : BaseApiController
{
    private readonly IPerformanceService _performanceService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<PerformanceController> _logger;

    public PerformanceController(
        IPerformanceService performanceService,
        IUnitOfWork unitOfWork,
        ILogger<PerformanceController> logger)
    {
        _performanceService = performanceService;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    /// <summary>
    /// Get today's performance for a symbol
    /// </summary>
    [HttpGet("today/{symbol}")]
    public async Task<IActionResult> GetTodayPerformance(string symbol)
    {
        try
        {
            var performance = await _performanceService.GetTodayPerformanceAsync(symbol.ToUpper());
            return OkResult(performance);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting today's performance for {Symbol}", symbol);
            return ErrorResult($"Error retrieving performance: {ex.Message}");
        }
    }

    /// <summary>
    /// Get weekly performance for a symbol
    /// </summary>
    [HttpGet("week/{symbol}")]
    public async Task<IActionResult> GetWeekPerformance(string symbol)
    {
        try
        {
            var performance = await _performanceService.GetWeekPerformanceAsync(symbol.ToUpper());
            return OkResult(performance);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting weekly performance for {Symbol}", symbol);
            return ErrorResult($"Error retrieving performance: {ex.Message}");
        }
    }

    /// <summary>
    /// Get monthly performance for a symbol
    /// </summary>
    [HttpGet("month/{symbol}")]
    public async Task<IActionResult> GetMonthPerformance(string symbol)
    {
        try
        {
            var performance = await _performanceService.GetMonthPerformanceAsync(symbol.ToUpper());
            return OkResult(performance);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting monthly performance for {Symbol}", symbol);
            return ErrorResult($"Error retrieving performance: {ex.Message}");
        }
    }

    /// <summary>
    /// Get performance history for a symbol
    /// </summary>
    [HttpGet("history/{symbol}")]
    public async Task<IActionResult> GetPerformanceHistory(
        string symbol,
        [FromQuery] int days = 30)
    {
        try
        {
            var endDate = DateTime.UtcNow.Date;
            var startDate = endDate.AddDays(-days);

            var history = await _performanceService.GetPerformanceHistoryAsync(
                symbol.ToUpper(), startDate, endDate);

            return OkResult(history);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting performance history for {Symbol}", symbol);
            return ErrorResult($"Error retrieving performance history: {ex.Message}");
        }
    }

    /// <summary>
    /// Get setup accuracy for all setups
    /// </summary>
    [HttpGet("accuracy")]
    public async Task<IActionResult> GetSetupAccuracy()
    {
        try
        {
            var accuracy = await _performanceService.GetAllSetupAccuracyAsync();
            return OkResult(accuracy);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting setup accuracy");
            return ErrorResult($"Error retrieving setup accuracy: {ex.Message}");
        }
    }

    /// <summary>
    /// Get setup accuracy for a specific setup
    /// </summary>
    [HttpGet("accuracy/{setupType}")]
    public async Task<IActionResult> GetSetupAccuracy(string setupType, [FromQuery] int windowMonths = 6)
    {
        try
        {
            var accuracy = await _performanceService.GetSetupAccuracyAsync(setupType, windowMonths);
            return OkResult(accuracy);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting setup accuracy for {SetupType}", setupType);
            return ErrorResult($"Error retrieving setup accuracy: {ex.Message}");
        }
    }
}
