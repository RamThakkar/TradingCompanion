using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for setup information
/// </summary>
[Route("api/[controller]")]
public class SetupController : BaseApiController
{
    private readonly IPerformanceService _performanceService;
    private readonly ILogger<SetupController> _logger;

    public SetupController(
        IPerformanceService performanceService,
        ILogger<SetupController> logger)
    {
        _performanceService = performanceService;
        _logger = logger;
    }

    /// <summary>
    /// Get all available setups with their details
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAllSetups()
    {
        try
        {
            var setups = GetSetupDefinitions();
            return OkResult(setups);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting setups");
            return ErrorResult($"Error retrieving setups: {ex.Message}");
        }
    }

    /// <summary>
    /// Get setup details with accuracy
    /// </summary>
    [HttpGet("{setupType}")]
    public async Task<IActionResult> GetSetupDetails(string setupType)
    {
        try
        {
            var setup = GetSetupDefinitions().FirstOrDefault(s => s.Id == setupType);
            if (setup == null)
                return NotFoundResult("Setup not found");

            var accuracy6M = await _performanceService.GetSetupAccuracyAsync(setupType, 6);
            var accuracy12M = await _performanceService.GetSetupAccuracyAsync(setupType, 12);

            return OkResult(new
            {
                Setup = setup,
                Accuracy6M = accuracy6M,
                Accuracy12M = accuracy12M
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting setup details for {SetupType}", setupType);
            return ErrorResult($"Error retrieving setup details: {ex.Message}");
        }
    }

    private List<SetupDefinition> GetSetupDefinitions()
    {
        return new List<SetupDefinition>
        {
            new() { Id = "Setup1_OpeningRangeBreakout", Name = "Opening Range Breakout", Category = "Morning Scalps", WinRate = 65, Priority = 1 },
            new() { Id = "Setup2_GapFillScalp", Name = "Gap Fill Scalp", Category = "Morning Scalps", WinRate = 70, Priority = 2 },
            new() { Id = "Setup3_930RejectionWick", Name = "9:30 Rejection Wick", Category = "Morning Scalps", WinRate = 68, Priority = 3 },
            new() { Id = "Setup4_10AMBreakout", Name = "10:00 AM Breakout", Category = "Morning Trend", WinRate = 58, Priority = 4 },
            new() { Id = "Setup5_20EMAPullback", Name = "20 EMA Pullback", Category = "Morning Trend", WinRate = 70, Priority = 5 },
            new() { Id = "Setup6_VWAPReclaim", Name = "VWAP Reclaim", Category = "Morning Trend", WinRate = 78, Priority = 6 },
            new() { Id = "Setup7_TrendDayBreakout", Name = "Trend Day Breakout", Category = "Morning Trend", WinRate = 72, Priority = 7 },
            new() { Id = "Setup8_LunchBreakRange", Name = "Lunch Break Range", Category = "Second Half", WinRate = 62, Priority = 8 },
            new() { Id = "Setup9_2PMReversal", Name = "2:00 PM Reversal", Category = "Second Half", WinRate = 68, Priority = 9 },
            new() { Id = "Setup10_ClosingMomentum", Name = "Closing Hour Momentum", Category = "Second Half", WinRate = 60, Priority = 10 },
            new() { Id = "Setup11_ExpiryBreakout", Name = "Expiry Breakout", Category = "Expiry Day", WinRate = 68, Priority = 11 },
            new() { Id = "Setup12_ExpiryPin", Name = "Expiry Pin", Category = "Expiry Day", WinRate = 72, Priority = 12 },
            new() { Id = "Setup13_OversoldGapRecovery", Name = "Oversold Gap Recovery", Category = "Premium Alpha", WinRate = 87, Priority = 13 },
            new() { Id = "Setup14_WeeklyPivotTrap", Name = "Weekly Pivot Trap", Category = "Premium Alpha", WinRate = 84, Priority = 14 },
            new() { Id = "Setup15_MonthlyExpiryPin", Name = "Monthly Expiry Pin", Category = "Premium Alpha", WinRate = 81, Priority = 15 }
        };
    }
}

/// <summary>
/// Setup definition model
/// </summary>
public class SetupDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public decimal WinRate { get; set; }
    public int Priority { get; set; }
}