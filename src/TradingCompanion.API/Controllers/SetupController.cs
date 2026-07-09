using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for trading setup definitions and details.
/// </summary>
[Route("api/[controller]")]
public class SetupController : BaseApiController
{
    private readonly IPerformanceService _performanceService;

    public SetupController(IPerformanceService performanceService)
    {
        _performanceService = performanceService;
    }

    /// <summary>Get all available trading setups with their base stats.</summary>
    [HttpGet]
    public IActionResult GetAllSetups()
    {
        return Ok(SetupDefinitions.All);
    }

    /// <summary>Get detailed info for a specific setup including historical accuracy.</summary>
    [HttpGet("{setupType}")]
    public async Task<IActionResult> GetSetupDetails(string setupType)
    {
        var setup = SetupDefinitions.All.FirstOrDefault(s => s.Id == setupType);
        if (setup == null)
            throw new BuildingBlocks.Exceptions.NotFoundException("Setup", setupType);

        var accuracy6M = await _performanceService.GetSetupAccuracyAsync(setupType, 6);
        var accuracy12M = await _performanceService.GetSetupAccuracyAsync(setupType, 12);

        return Ok(new { Setup = setup, Accuracy6M = accuracy6M, Accuracy12M = accuracy12M });
    }
}

/// <summary>
/// Static setup definitions (read-only reference data).
/// </summary>
internal static class SetupDefinitions
{
    public static readonly List<SetupDefinitionDto> All = new()
    {
        new("Setup1_OpeningRangeBreakout", "Opening Range Breakout", "Morning Scalps", 65, 1),
        new("Setup2_GapFillScalp", "Gap Fill Scalp", "Morning Scalps", 70, 2),
        new("Setup3_930RejectionWick", "9:30 Rejection Wick", "Morning Scalps", 68, 3),
        new("Setup4_10AMBreakout", "10:00 AM Breakout", "Morning Trend", 58, 4),
        new("Setup5_20EMAPullback", "20 EMA Pullback", "Morning Trend", 70, 5),
        new("Setup6_VWAPReclaim", "VWAP Reclaim", "Morning Trend", 78, 6),
        new("Setup7_TrendDayBreakout", "Trend Day Breakout", "Morning Trend", 72, 7),
        new("Setup8_LunchBreakRange", "Lunch Break Range", "Second Half", 62, 8),
        new("Setup9_2PMReversal", "2:00 PM Reversal", "Second Half", 68, 9),
        new("Setup10_ClosingMomentum", "Closing Momentum", "Second Half", 60, 10),
        new("Setup11_ExpiryBreakout", "Expiry Breakout", "Expiry Day", 68, 11),
        new("Setup12_ExpiryPin", "Expiry Pin", "Expiry Day", 72, 12),
        new("Setup13_OversoldGapRecovery", "Oversold Gap Recovery", "Premium Alpha", 87, 13),
        new("Setup14_WeeklyPivotTrap", "Weekly Pivot Trap", "Premium Alpha", 84, 14),
        new("Setup15_MonthlyExpiryPin", "Monthly Expiry Pin", "Premium Alpha", 81, 15),
    };
}

public record SetupDefinitionDto(string Id, string Name, string Category, decimal WinRate, int Priority);
