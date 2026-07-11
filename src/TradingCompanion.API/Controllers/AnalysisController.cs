using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Core.Engine;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Market analysis endpoints — Daily, Weekly, Monthly.
/// Provides complete indicator-backed analysis with zero ambiguity.
/// </summary>
[Route("api/[controller]")]
public class AnalysisController : BaseApiController
{
    private readonly AnalysisEngine _analysisEngine;

    public AnalysisController(AnalysisEngine analysisEngine)
    {
        _analysisEngine = analysisEngine;
    }

    /// <summary>
    /// Get DAILY analysis for a symbol.
    /// Live during market hours — shows today's bias, levels, game plan.
    /// </summary>
    [HttpGet("daily/{symbol}")]
    public async Task<IActionResult> GetDailyAnalysis(string symbol)
    {
        var report = await _analysisEngine.GenerateDailyAnalysisAsync(symbol.ToUpper());
        return Ok(report, $"Daily analysis for {symbol.ToUpper()}");
    }

    /// <summary>
    /// Get WEEKLY analysis for a symbol.
    /// Week review + next week playbook with all indicators.
    /// </summary>
    [HttpGet("weekly/{symbol}")]
    public async Task<IActionResult> GetWeeklyAnalysis(string symbol)
    {
        var report = await _analysisEngine.GenerateWeeklyAnalysisAsync(symbol.ToUpper());
        return Ok(report, $"Weekly analysis for {symbol.ToUpper()}");
    }

    /// <summary>
    /// Get MONTHLY analysis for a symbol.
    /// Big picture — trend, system performance, capital growth.
    /// </summary>
    [HttpGet("monthly/{symbol}")]
    public async Task<IActionResult> GetMonthlyAnalysis(string symbol)
    {
        var report = await _analysisEngine.GenerateMonthlyAnalysisAsync(symbol.ToUpper());
        return Ok(report, $"Monthly analysis for {symbol.ToUpper()}");
    }
}
