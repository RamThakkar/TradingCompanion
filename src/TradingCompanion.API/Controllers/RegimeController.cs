using Microsoft.AspNetCore.Mvc;
using TradingCompanion.API.Common.Exceptions;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for market regime operations.
/// </summary>
[Route("api/[controller]")]
public class RegimeController : BaseApiController
{
    private readonly IRegimeCalculator _regimeCalculator;
    private readonly IRedisCacheService _cacheService;
    private readonly IUnitOfWork _unitOfWork;

    public RegimeController(
        IRegimeCalculator regimeCalculator,
        IRedisCacheService cacheService,
        IUnitOfWork unitOfWork)
    {
        _regimeCalculator = regimeCalculator;
        _cacheService = cacheService;
        _unitOfWork = unitOfWork;
    }

    /// <summary>Get current market regime for a symbol.</summary>
    [HttpGet("{symbol}")]
    public async Task<IActionResult> GetRegime(string symbol)
    {
        var regime = await _cacheService.GetRegimeAsync(symbol.ToUpper());

        if (regime == null)
        {
            var score = await _regimeCalculator.CalculateMonthlyScorecardAsync(symbol.ToUpper(), DateTime.UtcNow);
            regime = score.Regime;
        }

        return Ok(new { Symbol = symbol.ToUpper(), Regime = regime });
    }

    /// <summary>Force recalculate regime for a symbol.</summary>
    [HttpPost("calculate/{symbol}")]
    public async Task<IActionResult> CalculateRegime(string symbol)
    {
        var shouldUpdate = await _regimeCalculator.ShouldUpdateRegimeAsync(symbol.ToUpper());

        var score = await _regimeCalculator.CalculateMonthlyScorecardAsync(symbol.ToUpper(), DateTime.UtcNow);
        await _cacheService.SetRegimeAsync(symbol.ToUpper(), score.Regime);

        return Ok(new { Symbol = symbol.ToUpper(), Regime = score.Regime, Updated = true });
    }
}
