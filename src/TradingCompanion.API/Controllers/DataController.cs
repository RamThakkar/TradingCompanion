using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for market data
/// </summary>
[Route("api/[controller]")]
public class DataController : BaseApiController
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<DataController> _logger;

    public DataController(
        IUnitOfWork unitOfWork,
        IRedisCacheService cacheService,
        ILogger<DataController> logger)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _logger = logger;
    }

    /// <summary>
    /// Get candles for a symbol
    /// </summary>
    [HttpGet("candles/{symbol}")]
    public async Task<IActionResult> GetCandles(
        string symbol,
        [FromQuery] string timeframe = "FifteenMinute",
        [FromQuery] int count = 50)
    {
        try
        {
            var timeFrame = Enum.Parse<TimeFrame>(timeframe);
            var candles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbol.ToUpper(), timeFrame, count);

            return OkResult(candles);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting candles for {Symbol}", symbol);
            return ErrorResult($"Error retrieving candles: {ex.Message}");
        }
    }

    /// <summary>
    /// Get daily data for a symbol
    /// </summary>
    [HttpGet("daily/{symbol}")]
    public async Task<IActionResult> GetDailyData(string symbol)
    {
        try
        {
            var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol.ToUpper());
            return OkResult(dailyData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting daily data for {Symbol}", symbol);
            return ErrorResult($"Error retrieving daily data: {ex.Message}");
        }
    }

    /// <summary>
    /// Get India VIX data
    /// </summary>
    [HttpGet("vix")]
    public async Task<IActionResult> GetVIX([FromQuery] int count = 30)
    {
        try
        {
            var vixData = await _unitOfWork.VIXRepository.GetRangeAsync(
                DateTime.UtcNow.AddDays(-count), DateTime.UtcNow);

            return OkResult(vixData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting VIX data");
            return ErrorResult($"Error retrieving VIX data: {ex.Message}");
        }
    }

    /// <summary>
    /// Get current market context for a symbol
    /// </summary>
    [HttpGet("context/{symbol}")]
    public async Task<IActionResult> GetMarketContext(string symbol)
    {
        try
        {
            var context = await _cacheService.GetMarketContextAsync(symbol.ToUpper());
            return OkResult(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting market context for {Symbol}", symbol);
            return ErrorResult($"Error retrieving market context: {ex.Message}");
        }
    }
}
