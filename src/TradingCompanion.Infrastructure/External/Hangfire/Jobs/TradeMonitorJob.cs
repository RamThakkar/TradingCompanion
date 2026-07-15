using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Engine;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Monitors open trades every minute during market hours.
/// When a trade hits SL/T1/T2:
/// 1. Closes the trade with P&L
/// 2. Updates SetupAccuracy (self-learning loop)
/// 3. Broadcasts trade update to dashboard
/// </summary>
public class TradeMonitorJob
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;
    private readonly IProbabilityEngine _probabilityEngine;
    private readonly IEventBroadcaster _eventBroadcaster;
    private readonly SignalTrackerService _trackerService;
    private readonly ILogger<TradeMonitorJob> _logger;

    public TradeMonitorJob(
        IUnitOfWork unitOfWork,
        IRedisCacheService cacheService,
        IProbabilityEngine probabilityEngine,
        IEventBroadcaster eventBroadcaster,
        SignalTrackerService trackerService,
        ILogger<TradeMonitorJob> logger)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _probabilityEngine = probabilityEngine;
        _eventBroadcaster = eventBroadcaster;
        _trackerService = trackerService;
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
        try
        {
            var currentPrice = await GetCurrentPriceAsync(trade.Symbol?.Code ?? string.Empty);
            if (currentPrice == null || currentPrice == 0) return;

            // Auto-close at 3:15 PM IST — no overnight positions
            var istNow = DateTime.UtcNow.AddHours(5.5);
            if (istNow.TimeOfDay >= new TimeSpan(15, 15, 0))
            {
                await CloseTradeAsync(trade, TradeStatus.ManuallyClosed, currentPrice.Value);
                _logger.LogInformation("Trade {Id} auto-closed at 3:15 PM: {Symbol} @ {Price}",
                    trade.Id, trade.Symbol?.Code, currentPrice.Value);
                return;
            }

            // 45-min timeout: if trade open > 45 min and NOT in profit → close it
            var tradeAge = (DateTime.UtcNow - trade.EntryTime).TotalMinutes;
            if (tradeAge >= 45)
            {
                var pnl = trade.Direction == "Long"
                    ? currentPrice.Value - trade.EntryPrice
                    : trade.EntryPrice - currentPrice.Value;

                if (pnl <= 0) // Not in profit or breakeven
                {
                    await CloseTradeAsync(trade, TradeStatus.ManuallyClosed, currentPrice.Value);
                    _logger.LogInformation(
                        "Trade {Id} timeout-closed (45 min, no profit): {Symbol} P&L={PnL:F1}pts",
                        trade.Id, trade.Symbol?.Code, pnl);

                    // Broadcast message to dashboard
                    await _eventBroadcaster.BroadcastTradeUpdateAsync(new
                    {
                        TradeId = trade.Id,
                        Symbol = trade.Symbol?.Code,
                        Status = "TimeoutClosed",
                        Message = $"Trade closed — 45 min, no profit. Market in range.",
                        ProfitPoints = pnl
                    });
                    return;
                }
            }

        // Check SL hit
        if (trade.Direction == "Long" && currentPrice <= trade.StopLoss)
        {
            await CloseTradeAsync(trade, TradeStatus.SLHit, currentPrice.Value);
        }
        else if (trade.Direction == "Short" && currentPrice >= trade.StopLoss)
        {
            await CloseTradeAsync(trade, TradeStatus.SLHit, currentPrice.Value);
        }
        // Check T1 hit
        else if (trade.Direction == "Long" && currentPrice >= trade.Target1)
        {
            await CloseTradeAsync(trade, TradeStatus.T1Hit, currentPrice.Value);
        }
        else if (trade.Direction == "Short" && currentPrice <= trade.Target1)
        {
            await CloseTradeAsync(trade, TradeStatus.T1Hit, currentPrice.Value);
        }
        // Check T2 hit
        else if (trade.Direction == "Long" && currentPrice >= trade.Target2)
        {
            await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
        }
        else if (trade.Direction == "Short" && currentPrice <= trade.Target2)
        {
            await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
        }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error monitoring trade {TradeId} for {Symbol}", trade.Id, trade.Symbol?.Code);
        }
    }

    private async Task<decimal?> GetCurrentPriceAsync(string symbolCode)
    {
        if (string.IsNullOrEmpty(symbolCode)) return null;
        return await _cacheService.GetAsync<decimal?>($"price:{symbolCode}");
    }

    private async Task CloseTradeAsync(TradeJournal trade, TradeStatus status, decimal exitPrice)
    {
        // 1. Close the trade
        trade.Status = status;
        trade.ExitPrice = exitPrice;
        trade.ExitTime = DateTime.UtcNow;
        trade.ProfitPoints = trade.Direction == "Long"
            ? exitPrice - trade.EntryPrice
            : trade.EntryPrice - exitPrice;

        // Calculate risk-reward achieved
        var risk = Math.Abs(trade.EntryPrice - trade.StopLoss);
        if (risk > 0)
        {
            trade.RiskRewardAchieved = Math.Abs(trade.ProfitPoints ?? 0) / risk;
        }
        else
        {
            trade.RiskRewardAchieved = 0; // Guard: SL == Entry (shouldn't happen but prevent crash)
        }

        _unitOfWork.TradeJournalRepository.Update(trade);

        // Stage 13: Record trade result for consecutive-loss tracking
        try
        {
            var symbolCode = trade.Symbol?.Code ?? "";
            var setupName = trade.SetupUsed ?? "";
            var isWin = status == TradeStatus.T1Hit || status == TradeStatus.T2Hit;
            var dayKey = $"{symbolCode}_{DateTime.UtcNow:yyyy-MM-dd}";

            var tracker = _trackerService.GetOrCreateTracker(dayKey);
            tracker.RecordTradeResult(setupName, isWin);
            tracker.RecordTradeClose(DateTime.UtcNow);

            if (tracker.IsSetupDisabled(setupName))
            {
                _logger.LogWarning("Stage 13: Setup '{Setup}' DISABLED for {Symbol} today (2 consecutive losses)",
                    setupName, symbolCode);
            }
        }
        catch { }

        // 2. ALSO update the Signal table (so performance.html shows correct status)
        try
        {
            var exitReason = status == TradeStatus.T1Hit ? "T1 Hit"
                : status == TradeStatus.T2Hit ? "T2 Hit"
                : status == TradeStatus.SLHit ? "SL Hit"
                : "Closed";

            await _unitOfWork.SignalRepository.UpdateSignalResultAsync(
                trade.SymbolId, trade.EntryPrice, exitPrice, trade.ProfitPoints ?? 0, exitReason);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not update Signal record for trade {TradeId}", trade.Id);
        }

        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation("Trade {TradeId} closed: {Status} at {ExitPrice:F2}, P&L: {ProfitPoints:F2} pts",
            trade.Id, status, exitPrice, trade.ProfitPoints);

        // 2. SELF-LEARNING: Update SetupAccuracy so probability scores improve over time
        if (!string.IsNullOrEmpty(trade.SetupUsed))
        {
            var wasSuccessful = status == TradeStatus.T1Hit || status == TradeStatus.T2Hit;
            var riskReward = trade.RiskRewardAchieved ?? 0;

            await _probabilityEngine.UpdateSetupAccuracyAsync(trade.SetupUsed, wasSuccessful, riskReward);

            _logger.LogInformation("SetupAccuracy updated: {Setup} → {Result} (RR: {RR:F2})",
                trade.SetupUsed, wasSuccessful ? "WIN" : "LOSS", riskReward);
        }

        // 3. Broadcast trade update to dashboard
        await _eventBroadcaster.BroadcastTradeUpdateAsync(new
        {
            TradeId = trade.Id,
            Symbol = trade.Symbol?.Code,
            Status = status.ToString(),
            ExitPrice = exitPrice,
            ProfitPoints = trade.ProfitPoints,
            RiskRewardAchieved = trade.RiskRewardAchieved
        });

        // 4. Broadcast P&L update so Today's P&L card refreshes
        try
        {
            var allTodaySignals = await _unitOfWork.SignalRepository.GetSignalsWithResultsAsync(DateTime.UtcNow.Date, DateTime.UtcNow);
            var wins = allTodaySignals.Count(s => s.ProfitPoints > 0);
            var losses = allTodaySignals.Count(s => s.ProfitPoints < 0);
            var netPts = allTodaySignals.Where(s => s.ProfitPoints != null).Sum(s => s.ProfitPoints ?? 0);

            await _eventBroadcaster.BroadcastPnLUpdateAsync(new
            {
                NetPnLPoints = netPts,
                NetPnLAmount = netPts * 25,
                WinningTrades = wins,
                LosingTrades = losses,
                RemainingTrades = Math.Max(0, 3 - wins - losses),
                WinRate = (wins + losses) > 0 ? Math.Round((decimal)wins / (wins + losses) * 100, 0) : 0,
                CanTrade = (wins + losses) < 3
            });
        }
        catch { /* P&L broadcast failure is non-critical */ }
    }
}
