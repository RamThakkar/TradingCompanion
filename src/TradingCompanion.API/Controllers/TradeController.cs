using AutoMapper;
using Microsoft.AspNetCore.Mvc;
using TradingCompanion.API.DTOs.Requests;
using TradingCompanion.Application.DTOs;
using TradingCompanion.BuildingBlocks.Exceptions;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for trade management (CRUD operations on trade journal).
/// </summary>
[Route("api/[controller]")]
public class TradeController : BaseApiController
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;
    private readonly IMapper _mapper;
    private readonly ILogger<TradeController> _logger;

    public TradeController(
        IUnitOfWork unitOfWork,
        IRedisCacheService cacheService,
        IMapper mapper,
        ILogger<TradeController> logger)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _mapper = mapper;
        _logger = logger;
    }

    /// <summary>Get all trades for a symbol within a date range.</summary>
    [HttpGet("{symbol}")]
    public async Task<IActionResult> GetTrades(string symbol, [FromQuery] int days = 30)
    {
        var startDate = DateTime.UtcNow.AddDays(-days);
        var trades = await _unitOfWork.TradeJournalRepository.GetTradesForSymbolAsync(
            symbol.ToUpper(), startDate, DateTime.UtcNow);

        return Ok(_mapper.Map<List<TradeDto>>(trades));
    }

    /// <summary>Get all open trades for a symbol.</summary>
    [HttpGet("open/{symbol}")]
    public async Task<IActionResult> GetOpenTrades(string symbol)
    {
        var trades = await _unitOfWork.TradeJournalRepository.GetOpenTradesAsync(symbol.ToUpper());
        return Ok(_mapper.Map<List<TradeDto>>(trades));
    }

    /// <summary>Get the active trade (first open) for a symbol.</summary>
    [HttpGet("active/{symbol}")]
    public async Task<IActionResult> GetActiveTrade(string symbol)
    {
        var trade = await _unitOfWork.TradeJournalRepository.GetActiveTradeAsync(symbol.ToUpper());
        return Ok(_mapper.Map<TradeDto?>(trade));
    }

    /// <summary>Create a new trade entry.</summary>
    [HttpPost]
    public async Task<IActionResult> CreateTrade([FromBody] CreateTradeRequest request)
    {
        var symbol = await _unitOfWork.SymbolRepository.GetByCodeAsync(request.Symbol.ToUpper())
            ?? throw new NotFoundException("Symbol", request.Symbol);

        var trade = new Domain.Entities.TradeJournal
        {
            SymbolId = symbol.Id,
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
        await _cacheService.ClearSymbolCacheAsync(request.Symbol.ToUpper());

        _logger.LogInformation("Trade created: {Symbol} {Direction} at {EntryPrice}",
            request.Symbol, request.Direction, request.EntryPrice);

        return Created(_mapper.Map<TradeDto>(trade), "Trade created successfully");
    }

    /// <summary>Update a trade (close, update SL, add notes).</summary>
    [HttpPut("{id:long}")]
    public async Task<IActionResult> UpdateTrade(long id, [FromBody] UpdateTradeRequest request)
    {
        var trade = await _unitOfWork.TradeJournalRepository.GetByIdAsync(id)
            ?? throw new NotFoundException("Trade", id);

        if (!string.IsNullOrEmpty(request.Status))
            trade.Status = Enum.Parse<TradeStatus>(request.Status);

        if (request.ExitPrice.HasValue)
        {
            trade.ExitPrice = request.ExitPrice.Value;
            trade.ExitTime = DateTime.UtcNow;
            trade.ProfitPoints = trade.Direction == "Long"
                ? request.ExitPrice.Value - trade.EntryPrice
                : trade.EntryPrice - request.ExitPrice.Value;
        }

        if (!string.IsNullOrEmpty(request.Notes))
            trade.Notes = request.Notes;

        _unitOfWork.TradeJournalRepository.Update(trade);
        await _unitOfWork.SaveChangesAsync();
        await _cacheService.ClearSymbolCacheAsync(trade.Symbol?.Code ?? string.Empty);

        _logger.LogInformation("Trade {TradeId} updated: {Status}", id, trade.Status);

        return Ok(_mapper.Map<TradeDto>(trade), "Trade updated successfully");
    }
}
