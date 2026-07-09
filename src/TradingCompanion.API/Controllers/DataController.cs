using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for market data (candles, daily data, VIX, context).
/// </summary>
[Route("api/[controller]")]
public class DataController : BaseApiController
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;

    public DataController(IUnitOfWork unitOfWork, IRedisCacheService cacheService)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
    }

    /// <summary>Get latest candles for a symbol.</summary>
    [HttpGet("candles/{symbol}")]
    public async Task<IActionResult> GetCandles(
        string symbol,
        [FromQuery] string timeframe = "FifteenMinute",
        [FromQuery] int count = 50)
    {
        var tf = Enum.Parse<TimeFrame>(timeframe);
        var candles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol.ToUpper(), tf, count);
        return Ok(candles);
    }

    /// <summary>Get latest daily technical data for a symbol.</summary>
    [HttpGet("daily/{symbol}")]
    public async Task<IActionResult> GetDailyData(string symbol)
    {
        var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol.ToUpper());
        return Ok(dailyData);
    }

    /// <summary>Get India VIX data for a date range.</summary>
    [HttpGet("vix")]
    public async Task<IActionResult> GetVIX([FromQuery] int days = 30)
    {
        var vixData = await _unitOfWork.VIXRepository.GetRangeAsync(
            DateTime.UtcNow.AddDays(-days), DateTime.UtcNow);
        return Ok(vixData);
    }

    /// <summary>Get current market context (regime, indicators, expiry status).</summary>
    [HttpGet("context/{symbol}")]
    public async Task<IActionResult> GetMarketContext(string symbol)
    {
        var context = await _cacheService.GetMarketContextAsync(symbol.ToUpper());
        return Ok(context);
    }
}
