using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for trade management
/// </summary>
[Route("api/[controller]")]
public class TradeController : BaseApiController
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<TradeController> _logger;

    public TradeController(
        IUnitOfWork unitOfWork,
        IRedisCacheService cacheService,
        ILogger<TradeController> logger)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _logger = logger;
    }

    /// <summary>
    /// Get all trades for a symbol
    /// </summary>
    [HttpGet("{symbol}")]
    public async Task<IActionResult> GetTrades(string symbol, [FromQuery] int days = 30)
    {
        try
        {
            var startDate = DateTime.UtcNow.AddDays(-days);
            var trades = await _unitOfWork.TradeJournalRepository.GetTradesForSymbolAsync(
                symbol.ToUpper(), startDate, DateTime.UtcNow);

            return OkResult(trades);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting trades for {Symbol}", symbol);
            return ErrorResult($"Error retrieving trades: {ex.Message}");
        }
    }

    /// <summary>
    /// Get open trades for a symbol
    /// </summary>
    [HttpGet("open/{symbol}")]
    public async Task<IActionResult> GetOpenTrades(string symbol)
    {
        try
        {
            var trades = await _unitOfWork.TradeJournalRepository.GetOpenTradesAsync(symbol.ToUpper());
            return OkResult(trades);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting open trades for {Symbol}", symbol);
            return ErrorResult($"Error retrieving open trades: {ex.Message}");
        }
    }

    /// <summary>
    /// Get active trade (first open trade) for a symbol
    /// </summary>
    [HttpGet("active/{symbol}")]
    public async Task<IActionResult> GetActiveTrade(string symbol)
    {
        try
        {
            var trade = await _unitOfWork.TradeJournalRepository.GetActiveTradeAsync(symbol.ToUpper());
            return OkResult(trade);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting active trade for {Symbol}", symbol);
            return ErrorResult($"Error retrieving active trade: {ex.Message}");
        }
    }

    /// <summary>
    /// Create a new trade
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> CreateTrade([FromBody] CreateTradeRequest request)
    {
        try
        {
            // Validate request
            if (string.IsNullOrEmpty(request.Symbol))
                return ErrorResult("Symbol is required");

            // Create trade entity
            var trade = new TradingCompanion.Domain.Entities.TradeJournal
            {
                SymbolId = await GetSymbolIdAsync(request.Symbol),
                Direction = request.Direction,
                EntryPrice = request.EntryPrice,
                StopLoss = request.StopLoss,
                Target1 = request.Target1,
                Target2 = request.Target2,
                Quantity = request.Quantity,
                Status = TradeStatus.Open,
                SetupUsed = request.SetupUsed,
                Notes = request.Notes,
                EntryTime = DateTime.UtcNow
            };

            await _unitOfWork.TradeJournalRepository.AddAsync(trade);
            await _unitOfWork.SaveChangesAsync();

            // Update cache to reflect active trade
            await _cacheService.ClearSymbolCacheAsync(request.Symbol.ToUpper());

            _logger.LogInformation("Trade created: {Symbol} {Direction} at {EntryPrice}",
                request.Symbol, request.Direction, request.EntryPrice);

            return OkResult(trade, "Trade created successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating trade");
            return ErrorResult($"Error creating trade: {ex.Message}");
        }
    }

    /// <summary>
    /// Update a trade (close, update SL, etc.)
    /// </summary>
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateTrade(long id, [FromBody] UpdateTradeRequest request)
    {
        try
        {
            var trade = await _unitOfWork.TradeJournalRepository.GetByIdAsync(id);
            if (trade == null)
                return NotFoundResult("Trade not found");

            // Update status
            if (!string.IsNullOrEmpty(request.Status))
            {
                trade.Status = Enum.Parse<TradeStatus>(request.Status);
            }

            // Update exit price
            if (request.ExitPrice.HasValue)
            {
                trade.ExitPrice = request.ExitPrice.Value;
                trade.ExitTime = DateTime.UtcNow;
                trade.ProfitPoints = trade.Direction == "Long"
                    ? request.ExitPrice.Value - trade.EntryPrice
                    : trade.EntryPrice - request.ExitPrice.Value;
            }

            // Update notes
            if (!string.IsNullOrEmpty(request.Notes))
            {
                trade.Notes = request.Notes;
            }

            trade.UpdatedAt = DateTime.UtcNow;

            _unitOfWork.TradeJournalRepository.Update(trade);
            await _unitOfWork.SaveChangesAsync();

            // Clear cache
            await _cacheService.ClearSymbolCacheAsync(trade.Symbol?.Code ?? string.Empty);

            _logger.LogInformation("Trade {TradeId} updated: {Status}", id, trade.Status);

            return OkResult(trade, "Trade updated successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating trade {TradeId}", id);
            return ErrorResult($"Error updating trade: {ex.Message}");
        }
    }

    private async Task<long> GetSymbolIdAsync(string symbolCode)
    {
        var symbol = await _unitOfWork.CandleRepository.GetLatestCandleAsync(symbolCode, TimeFrame.FifteenMinute);
        // This is a placeholder - should get from Symbol table
        return await Task.FromResult(1L);
    }
}

/// <summary>
/// Request model for creating a trade
/// </summary>
public class CreateTradeRequest
{
    public string Symbol { get; set; } = string.Empty;
    public string Direction { get; set; } = "Long";
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public int Quantity { get; set; } = 1;
    public string? SetupUsed { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Request model for updating a trade
/// </summary>
public class UpdateTradeRequest
{
    public string? Status { get; set; }
    public decimal? ExitPrice { get; set; }
    public string? Notes { get; set; }
}
