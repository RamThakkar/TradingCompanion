using Hangfire;
using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

public class TradeMonitorJob
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<TradeMonitorJob> _logger;

    public TradeMonitorJob(
        IUnitOfWork unitOfWork,
        IRedisCacheService cacheService,
        ILogger<TradeMonitorJob> logger)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        _logger.LogDebug("Trade Monitor Job running at {Time}", DateTime.Now);

        try
        {
            var symbols = await _unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

            foreach (var symbol in symbols)
            {
                var openTrades = await _unitOfWork.TradeJournalRepository.GetOpenTradesAsync(symbol.Code);

                foreach (var trade in openTrades)
                {
                    await MonitorTradeAsync(trade);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Trade Monitor Job failed");
        }
    }

    private async Task MonitorTradeAsync(TradeJournal trade)
    {
        // Get current price for the symbol
        var currentPrice = await GetCurrentPriceAsync(trade.Symbol.Code);
        if (currentPrice == null) return;

        // Check if SL is hit
        if (trade.Direction == "Long" && currentPrice <= trade.StopLoss)
        {
            await CloseTradeAsync(trade, TradeStatus.SLHit, currentPrice.Value);
        }
        else if (trade.Direction == "Short" && currentPrice >= trade.StopLoss)
        {
            await CloseTradeAsync(trade, TradeStatus.SLHit, currentPrice.Value);
        }
        // Check if T1 is hit
        else if (trade.Direction == "Long" && currentPrice >= trade.Target1)
        {
            await CloseTradeAsync(trade, TradeStatus.T1Hit, currentPrice.Value);
        }
        else if (trade.Direction == "Short" && currentPrice <= trade.Target1)
        {
            await CloseTradeAsync(trade, TradeStatus.T1Hit, currentPrice.Value);
        }
        // Check if T2 is hit
        else if (trade.Direction == "Long" && currentPrice >= trade.Target2)
        {
            await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
        }
        else if (trade.Direction == "Short" && currentPrice <= trade.Target2)
        {
            await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
        }
    }

    private async Task<decimal?> GetCurrentPriceAsync(string symbolCode)
    {
        // Get from cache or live feed
        return await _cacheService.GetAsync<decimal>($"price:{symbolCode}");
    }

    private async Task CloseTradeAsync(TradeJournal trade, TradeStatus status, decimal exitPrice)
    {
        trade.Status = status;
        trade.ExitPrice = exitPrice;
        trade.ExitTime = DateTime.UtcNow;
        trade.ProfitPoints = trade.Direction == "Long"
            ? exitPrice - trade.EntryPrice
            : trade.EntryPrice - exitPrice;

        _unitOfWork.TradeJournalRepository.Update(trade);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("Trade {TradeId} closed: {Status} at {ExitPrice:F2}, P&L: {ProfitPoints:F2}",
            trade.Id, status, exitPrice, trade.ProfitPoints);
    }
}
