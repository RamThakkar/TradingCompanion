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
            var symbolCode = trade.Symbol?.Code ?? string.Empty;
            var currentPrice = await GetCurrentPriceAsync(symbolCode);
            if (currentPrice == null || currentPrice == 0) return;

            var isLong = trade.Direction == "Long";

            // Auto-close at 3:15 PM IST — no overnight positions
            var istNow = DateTime.UtcNow.AddHours(5.5);
            if (istNow.TimeOfDay >= new TimeSpan(15, 15, 0))
            {
                await CloseTradeAsync(trade, TradeStatus.ManuallyClosed, currentPrice.Value);
                _logger.LogInformation("Trade {Id} auto-closed at 3:15 PM: {Symbol} @ {Price}",
                    trade.Id, symbolCode, currentPrice.Value);
                return;
            }

            // 45-min timeout: if trade open > 45 min and NOT in profit → close it
            // (Only applies to non-T1-booked trades — runners can stay longer)
            var tradeAge = (DateTime.UtcNow - trade.EntryTime).TotalMinutes;
            if (tradeAge >= 45 && !trade.T1Booked)
            {
                var pnl = isLong
                    ? currentPrice.Value - trade.EntryPrice
                    : trade.EntryPrice - currentPrice.Value;

                if (pnl <= 0)
                {
                    await CloseTradeAsync(trade, TradeStatus.ManuallyClosed, currentPrice.Value);
                    _logger.LogInformation(
                        "Trade {Id} timeout-closed (45 min, no profit): {Symbol} P&L={PnL:F1}pts",
                        trade.Id, symbolCode, pnl);

                    await _eventBroadcaster.BroadcastTradeUpdateAsync(new
                    {
                        TradeId = trade.Id,
                        Symbol = symbolCode,
                        Status = "TimeoutClosed",
                        Message = $"Trade closed — 45 min, no profit. Market in range.",
                        ProfitPoints = pnl
                    });
                    return;
                }
            }

            // === Use trailed SL if active (Stage 6), otherwise original SL ===
            var effectiveSL = trade.TrailedStopLoss ?? trade.StopLoss;

            // Check SL hit (against effective SL — original or trailed)
            if (isLong && currentPrice <= effectiveSL)
            {
                var status = trade.T1Booked ? TradeStatus.T2Hit : TradeStatus.SLHit;
                await CloseTradeAsync(trade, status, currentPrice.Value);
            }
            else if (!isLong && currentPrice >= effectiveSL)
            {
                var status = trade.T1Booked ? TradeStatus.T2Hit : TradeStatus.SLHit;
                await CloseTradeAsync(trade, status, currentPrice.Value);
            }
            // === STAGE 6: If T1 already booked, trail via swing points ===
            else if (trade.T1Booked)
            {
                // Check T2 hit (full target — close everything)
                if (isLong && currentPrice >= trade.Target2)
                {
                    await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
                }
                else if (!isLong && currentPrice <= trade.Target2)
                {
                    await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
                }
                else
                {
                    // Trail SL using 5-min swing points
                    await TrailStopLossViaSwingPointsAsync(trade, currentPrice.Value, symbolCode);
                }
            }
            // Check T1 hit — book 50% and start trailing the runner
            else if (isLong && currentPrice >= trade.Target1)
            {
                await BookT1AndStartTrailingAsync(trade, currentPrice.Value, symbolCode);
            }
            else if (!isLong && currentPrice <= trade.Target1)
            {
                await BookT1AndStartTrailingAsync(trade, currentPrice.Value, symbolCode);
            }
            // Check T2 hit (rare: price jumps past T1 directly to T2)
            else if (isLong && currentPrice >= trade.Target2)
            {
                await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
            }
            else if (!isLong && currentPrice <= trade.Target2)
            {
                await CloseTradeAsync(trade, TradeStatus.T2Hit, currentPrice.Value);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error monitoring trade {TradeId} for {Symbol}", trade.Id, trade.Symbol?.Code);
        }
    }

    /// <summary>
    /// Stage 6: Book T1 (50% exit) and start trailing the runner.
    /// Move SL to entry (breakeven) immediately on T1 hit.
    /// </summary>
    private async Task BookT1AndStartTrailingAsync(TradeJournal trade, decimal currentPrice, string symbolCode)
    {
        trade.T1Booked = true;
        trade.TrailedStopLoss = trade.EntryPrice; // Move to breakeven immediately
        trade.LastSwingPoint = trade.EntryPrice;

        _unitOfWork.TradeJournalRepository.Update(trade);
        await _unitOfWork.SaveChangesAsync();

        _logger.LogInformation(
            "Stage 6: T1 booked for trade {Id} ({Symbol}). Runner trailing from breakeven {Entry:F1}",
            trade.Id, symbolCode, trade.EntryPrice);

        // Broadcast T1 partial close
        await _eventBroadcaster.BroadcastTradeUpdateAsync(new
        {
            TradeId = trade.Id,
            Symbol = symbolCode,
            Status = "T1Booked",
            Message = $"T1 hit — 50% booked. Runner trailing via swing points.",
            ExitPrice = currentPrice,
            ProfitPoints = trade.Direction == "Long"
                ? currentPrice - trade.EntryPrice
                : trade.EntryPrice - currentPrice
        });
    }

    /// <summary>
    /// Stage 6: Trail runner's SL to each new confirmed swing point on 5-min chart.
    /// For LONG: trail SL up to latest confirmed swing LOW (above current SL).
    /// For SHORT: trail SL down to latest confirmed swing HIGH (below current SL).
    /// SL only ratchets in the favorable direction — never moves against the trade.
    /// </summary>
    private async Task TrailStopLossViaSwingPointsAsync(TradeJournal trade, decimal currentPrice, string symbolCode)
    {
        try
        {
            // Fetch recent 5-min candles from Redis cache
            var candles = await _cacheService.GetCandlesAsync(symbolCode, Domain.Enums.TimeFrame.FiveMinute);
            if (candles == null || candles.Count < 5) return;

            var isLong = trade.Direction == "Long";
            var currentSL = trade.TrailedStopLoss ?? trade.EntryPrice;
            decimal? newSwingPoint;

            if (isLong)
            {
                // For LONG trades: trail SL to latest confirmed swing LOW
                newSwingPoint = SwingPointDetector.GetLatestSwingLow(candles, 12);

                // Only move SL UP (ratchet) — never down
                if (newSwingPoint.HasValue && newSwingPoint.Value > currentSL && newSwingPoint.Value < currentPrice)
                {
                    trade.TrailedStopLoss = newSwingPoint.Value;
                    trade.LastSwingPoint = newSwingPoint.Value;

                    _unitOfWork.TradeJournalRepository.Update(trade);
                    await _unitOfWork.SaveChangesAsync();

                    _logger.LogInformation(
                        "Stage 6: Trailing SL raised for trade {Id} ({Symbol}): {OldSL:F1} → {NewSL:F1} (swing low)",
                        trade.Id, symbolCode, currentSL, newSwingPoint.Value);

                    await _eventBroadcaster.BroadcastTradeUpdateAsync(new
                    {
                        TradeId = trade.Id,
                        Symbol = symbolCode,
                        Status = "TrailUpdate",
                        Message = $"SL trailed → {newSwingPoint.Value:F0} (swing low)",
                        TrailedSL = newSwingPoint.Value
                    });
                }
            }
            else
            {
                // For SHORT trades: trail SL to latest confirmed swing HIGH
                newSwingPoint = SwingPointDetector.GetLatestSwingHigh(candles, 12);

                // Only move SL DOWN (ratchet) — never up
                if (newSwingPoint.HasValue && newSwingPoint.Value < currentSL && newSwingPoint.Value > currentPrice)
                {
                    trade.TrailedStopLoss = newSwingPoint.Value;
                    trade.LastSwingPoint = newSwingPoint.Value;

                    _unitOfWork.TradeJournalRepository.Update(trade);
                    await _unitOfWork.SaveChangesAsync();

                    _logger.LogInformation(
                        "Stage 6: Trailing SL lowered for trade {Id} ({Symbol}): {OldSL:F1} → {NewSL:F1} (swing high)",
                        trade.Id, symbolCode, currentSL, newSwingPoint.Value);

                    await _eventBroadcaster.BroadcastTradeUpdateAsync(new
                    {
                        TradeId = trade.Id,
                        Symbol = symbolCode,
                        Status = "TrailUpdate",
                        Message = $"SL trailed → {newSwingPoint.Value:F0} (swing high)",
                        TrailedSL = newSwingPoint.Value
                    });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Stage 6: Failed to trail SL for trade {TradeId}", trade.Id);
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
                _logger.LogWarning("Stage 13: Setup '{Setup}' DISABLED for {Symbol} today (4 consecutive losses)",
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
