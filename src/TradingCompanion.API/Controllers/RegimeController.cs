using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for market regime
/// </summary>
[Route("api/[controller]")]
public class RegimeController : BaseApiController
{
    private readonly IRegimeCalculator _regimeCalculator;
    private readonly IRedisCacheService _cacheService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<RegimeController> _logger;

    public RegimeController(
        IRegimeCalculator regimeCalculator,
        IRedisCacheService cacheService,
        IUnitOfWork unitOfWork,
        ILogger<RegimeController> logger)
    {
        _regimeCalculator = regimeCalculator;
        _cacheService = cacheService;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    /// <summary>
    /// Get current regime for a symbol
    /// </summary>
    [HttpGet("{symbol}")]
    public async Task<IActionResult> GetRegime(string symbol)
    {
        try
        {
            var regime = await _cacheService.GetRegimeAsync(symbol.ToUpper());
            if (regime == null)
            {
                // Calculate if not cached
                var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol.ToUpper());
                var vixData = await _unitOfWork.VIXRepository.GetRangeAsync(
                    DateTime.UtcNow.AddDays(-30), DateTime.UtcNow);

                // This would need full data list
                var score = await _regimeCalculator.CalculateMonthlyScorecardAsync(
                    symbol.ToUpper(), DateTime.UtcNow);
                regime = score.Regime;
            }

            return OkResult(new { Symbol = symbol, Regime = regime });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting regime for {Symbol}", symbol);
            return ErrorResult($"Error retrieving regime: {ex.Message}");
        }
    }

    /// <summary>
    /// Calculate and update regime
    /// </summary>
    [HttpPost("calculate/{symbol}")]
    public async Task<IActionResult> CalculateRegime(string symbol)
    {
        try
        {
            var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol.ToUpper());
            // This would need full data list for calculation

            var shouldUpdate = await _regimeCalculator.ShouldUpdateRegimeAsync(symbol.ToUpper());
            if (!shouldUpdate)
            {
                return OkResult(new { Symbol = symbol, Updated = false, Message = "No update needed" });
            }

            // Calculate and save
            var score = await _regimeCalculator.CalculateMonthlyScorecardAsync(
                symbol.ToUpper(), DateTime.UtcNow);

            // Create regime log
            var regimeLog = new TradingCompanion.Domain.Entities.RegimeLog
            {
                SymbolId = await GetSymbolIdAsync(symbol),
                RegimeDate = DateTime.UtcNow.Date,
                Regime = score.Regime,
                Score = score.TotalScore,
                MonthlyRangePercent = score.MonthlyRangePercent,
                ADXValue = score.ADXAverage,
                EMAPercentage = score.EMAPercentage,
                VIXAverage = score.VIXAverage
            };

            await _regimeCalculator.SaveRegimeAsync(regimeLog);
            await _cacheService.SetRegimeAsync(symbol.ToUpper(), score.Regime);

            return OkResult(new { Symbol = symbol, Regime = score.Regime, Updated = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating regime for {Symbol}", symbol);
            return ErrorResult($"Error calculating regime: {ex.Message}");
        }
    }

    private async Task<long> GetSymbolIdAsync(string symbolCode)
    {
        // This should fetch from Symbol table
        return await Task.FromResult(1L);
    }
}
