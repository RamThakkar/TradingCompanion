using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Setups;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Models;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Core signal generation engine.
/// 
/// Pipeline (every 15-min candle close):
/// 1. Evaluate all 15 setups
/// 2. Score triggered signals via ProbabilityEngine
/// 3. Run CrashDetection (broadcast alert if detected)
/// 4. Rank signals, mark best as recommended
/// 5. Save best signal to database (permanent record)
/// 6. Cache all signals in Redis
/// 7. Broadcast best signal + market context via SignalR
/// </summary>
public class SignalEngine : ISignalEngine
{
    private readonly IEnumerable<SetupBase> _setups;
    private readonly IProbabilityEngine _probabilityEngine;
    private readonly ICrashDetectionEngine _crashDetectionEngine;
    private readonly IRedisCacheService _cacheService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<SignalEngine> _logger;
    private readonly IEventBroadcaster _eventBroadcaster;
    private readonly IDailyPnLTracker _pnlTracker;
    private readonly IPositionSizingService _positionSizing;

    public SignalEngine(
        IEnumerable<SetupBase> setups,
        IProbabilityEngine probabilityEngine,
        ICrashDetectionEngine crashDetectionEngine,
        IRedisCacheService cacheService,
        IUnitOfWork unitOfWork,
        ILogger<SignalEngine> logger,
        IEventBroadcaster eventBroadcaster,
        IDailyPnLTracker pnlTracker,
        IPositionSizingService positionSizing)
    {
        _setups = setups.OrderBy(s => s.Priority);
        _probabilityEngine = probabilityEngine;
        _crashDetectionEngine = crashDetectionEngine;
        _cacheService = cacheService;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _eventBroadcaster = eventBroadcaster;
        _pnlTracker = pnlTracker;
        _positionSizing = positionSizing;
    }

    public async Task<SignalEngineResult> GenerateSignalsAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        _logger.LogInformation("Generating signals for {Symbol} at {Time:HH:mm:ss}", symbolCode, DateTime.Now);

        var result = new SignalEngineResult
        {
            Symbol = symbolCode,
            GeneratedAt = DateTime.UtcNow,
            AllSignals = new List<SignalEvaluation>()
        };

        // ===== PRE-CHECK: Can we still trade today? =====
        var tradingStatus = _pnlTracker.GetTradingStatus();
        if (!tradingStatus.CanTrade)
        {
            _logger.LogWarning("Trading STOPPED for today: {Reason}", tradingStatus.Reason);
            return result;
        }

        // ===== PRE-CHECK: No signals after 3:15 PM IST (market closing) =====
        var istNow = DateTime.UtcNow.AddHours(5.5);
        if (istNow.TimeOfDay >= new TimeSpan(15, 15, 0))
        {
            _logger.LogDebug("Signal generation blocked: after 3:15 PM IST");
            return result;
        }

        // ===== STEP 1: Run Crash Detection =====
        var crashAlert = await _crashDetectionEngine.DetectCrashAsync(symbolCode, candles, dailyData, context);
        if (crashAlert.IsCrashDetected)
        {
            _logger.LogWarning("CRASH ALERT for {Symbol}: {Type} (Confidence: {Score}%)",
                symbolCode, crashAlert.Type, crashAlert.ConfidenceScore);

            // Broadcast crash alert to dashboard (ATR-based levels)
            var crashATR = context.ATR > 0 ? context.ATR : 50m;
            await _eventBroadcaster.BroadcastSignalAsync(symbolCode, new SignalResult
            {
                Symbol = symbolCode,
                SignalType = SignalType.BuyPut,
                Setup = SetupType.Setup1_OpeningRangeBreakout,
                SetupName = $"CRASH: {crashAlert.Type}",
                EntryPrice = crashAlert.CurrentPrice,
                StopLoss = Math.Round(crashAlert.CurrentPrice + crashATR * 1.0m, 2),
                Target1 = Math.Round(crashAlert.CurrentPrice - crashATR * 1.5m, 2),
                Target2 = Math.Round(crashAlert.CurrentPrice - crashATR * 2.5m, 2),
                RiskRewardRatio = 1.5m,
                ConfidenceScore = crashAlert.ConfidenceScore,
                ProbabilityScore = crashAlert.ConfidenceScore,
                Reason = crashAlert.RecommendedAction ?? "Crash detected",
                GeneratedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15),
                IsRecommended = true,
                Rank = 0
            });
        }

        // ===== STEP 2: Evaluate all 15 setups =====
        foreach (var setup in _setups)
        {
            try
            {
                var evaluation = await setup.EvaluateAsync(symbolCode, candles, dailyData, context);

                if (evaluation != null && evaluation.IsTriggered)
                {
                    // Score with ProbabilityEngine
                    var probability = await _probabilityEngine.CalculateProbabilityAsync(
                        symbolCode, evaluation.Setup, context);

                    evaluation.ProbabilityScore = probability.FinalScore;
                    evaluation.ConfidenceScore = (evaluation.ConfidenceScore + probability.FinalScore) / 2;
                    result.AllSignals.Add(evaluation);

                    _logger.LogDebug("Setup {Setup} triggered for {Symbol} with score: {Score}%",
                        evaluation.Setup, symbolCode, evaluation.ProbabilityScore);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error evaluating setup {Setup} for {Symbol}", setup.Type, symbolCode);
            }
        }

        // ===== STEP 3: Rank and recommend =====
        if (result.AllSignals.Any())
        {
            var ranked = result.AllSignals
                .OrderByDescending(s => s.ProbabilityScore)
                .ToList();

            for (int i = 0; i < ranked.Count; i++)
            {
                ranked[i].Rank = i + 1;
                ranked[i].IsRecommended = i == 0 && ranked[i].ProbabilityScore >= 60;
            }

            result.AllSignals = ranked;
            result.BestSignal = ranked.FirstOrDefault();
            result.HasSignals = true;

            // ===== STEP 4: Cache in Redis =====
            await _cacheService.SetSignalsAsync(symbolCode, ranked);

            // ===== STEP 5: Save best signal to database (permanent record) =====
            if (result.BestSignal != null && result.BestSignal.IsRecommended)
            {
                await SaveSignalToDatabaseAsync(symbolCode, result.BestSignal);

                // ===== STEP 5b: AUTO-CREATE TRADE from signal (for TradeMonitorJob to track) =====
                // This closes the self-learning loop:
                // Signal → Trade → TradeMonitor (SL/T1/T2 hit) → UpdateAccuracy → Better future signals
                await AutoCreateTradeFromSignalAsync(symbolCode, result.BestSignal);
            }

            // ===== STEP 6: Broadcast best signal via SignalR (with position sizing) =====
            if (result.BestSignal != null && result.BestSignal.IsRecommended)
            {
                // Calculate position size
                var consecutiveLosses = _pnlTracker.GetConsecutiveLosses();
                var dailyPnl = _pnlTracker.GetNetPnLPoints();
                var posSize = _positionSizing.Calculate(
                    symbolCode,
                    result.BestSignal.EntryPrice,
                    result.BestSignal.StopLoss,
                    consecutiveLosses,
                    dailyPnl);

                var signalResult = new SignalResult
                {
                    Symbol = symbolCode,
                    SignalType = result.BestSignal.SignalType,
                    Setup = result.BestSignal.Setup,
                    SetupName = result.BestSignal.Setup.ToString(),
                    EntryPrice = result.BestSignal.EntryPrice,
                    StopLoss = result.BestSignal.StopLoss,
                    Target1 = result.BestSignal.Target1,
                    Target2 = result.BestSignal.Target2,
                    RiskRewardRatio = result.BestSignal.RiskReward,
                    ConfidenceScore = result.BestSignal.ConfidenceScore,
                    ProbabilityScore = result.BestSignal.ProbabilityScore,
                    Reason = result.BestSignal.Reason,
                    GeneratedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                    IsRecommended = true,
                    Rank = result.BestSignal.Rank
                };

                await _eventBroadcaster.BroadcastSignalAsync(symbolCode, signalResult);

                // Broadcast position sizing info alongside signal
                await _eventBroadcaster.BroadcastTradeUpdateAsync(new
                {
                    Symbol = symbolCode,
                    posSize.Lots,
                    posSize.Quantity,
                    posSize.LotSize,
                    posSize.SLPoints,
                    posSize.RiskAmount,
                    posSize.ActualRiskAmount,
                    posSize.ActualRiskPercent,
                    posSize.Reason,
                    Capital = _positionSizing.GetCapital(),
                    RiskPercent = _positionSizing.GetRiskPercent()
                });

                // Broadcast current P&L status
                var pnlSummary = _pnlTracker.GetDailySummary();
                await _eventBroadcaster.BroadcastPnLUpdateAsync(pnlSummary);

                _logger.LogInformation(
                    "Signal broadcasted: {Symbol} {Setup} | {Lots} lots ({Qty} qty) | Risk: ₹{Risk:F0}",
                    symbolCode, result.BestSignal.Setup, posSize.Lots, posSize.Quantity, posSize.ActualRiskAmount);
            }

            _logger.LogInformation(
                "Generated {Count} signals for {Symbol}. Best: {Setup} ({Score}%)",
                ranked.Count, symbolCode, ranked.First().Setup, ranked.First().ProbabilityScore);
        }
        else
        {
            _logger.LogInformation("No signals triggered for {Symbol} (evaluated {SetupCount} setups, ADX={ADX:F1}, Time={Time})",
                symbolCode, _setups.Count(), context.ADX, context.CurrentTime.ToString(@"hh\:mm"));
        }

        return result;
    }

    /// <summary>
    /// Save the signal to the Signals table in the database for permanent record.
    /// This enables performance tracking and the self-learning loop.
    /// </summary>
    private async Task SaveSignalToDatabaseAsync(string symbolCode, SignalEvaluation signal)
    {
        try
        {
            var symbol = await _unitOfWork.SymbolRepository.GetByCodeAsync(symbolCode);
            if (symbol == null) return;

            var dbSignal = new Signal
            {
                SymbolId = symbol.Id,
                Setup = signal.Setup,
                SignalType = signal.SignalType,
                EntryPrice = signal.EntryPrice,
                StopLoss = signal.StopLoss,
                Target1 = signal.Target1,
                Target2 = signal.Target2,
                RiskRewardRatio = signal.RiskReward,
                ConfidenceScore = signal.ConfidenceScore,
                ProbabilityScore = signal.ProbabilityScore,
                Reason = signal.Reason,
                GeneratedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                IsRecommended = signal.IsRecommended,
                Rank = signal.Rank,
                IsTaken = false,
                IsConfirmed = false,
                CreatedAt = DateTime.UtcNow
            };

            await _unitOfWork.SignalRepository.AddAsync(dbSignal);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogDebug("Signal saved to DB: {Symbol} {Setup} at {Price}",
                symbolCode, signal.Setup, signal.EntryPrice);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save signal to DB for {Symbol}", symbolCode);
            // Don't throw — signal was already broadcast, DB save failure is non-critical
        }
    }

    /// <summary>
    /// Auto-create a trade entry from a recommended signal.
    /// This is the BRIDGE that closes the self-learning loop:
    /// 
    /// Signal Generated → Trade Created (Open) → TradeMonitorJob checks every minute →
    /// SL/T1/T2 Hit → Trade Closed with P&L → UpdateSetupAccuracy → Better future signals
    /// 
    /// Without this, signals are just logged but never tracked for win/loss.
    /// </summary>
    private async Task AutoCreateTradeFromSignalAsync(string symbolCode, SignalEvaluation signal)
    {
        try
        {
            // Check if there's already an open trade for this symbol (max 1 at a time)
            var existingTrade = await _unitOfWork.TradeJournalRepository.GetActiveTradeAsync(symbolCode);
            if (existingTrade != null)
            {
                _logger.LogDebug("Skipping auto-trade for {Symbol} — already has active trade #{Id}",
                    symbolCode, existingTrade.Id);
                return;
            }

            var symbol = await _unitOfWork.SymbolRepository.GetByCodeAsync(symbolCode);
            if (symbol == null) return;

            var direction = signal.SignalType == SignalType.BuyCall ? "Long" : "Short";
            var posSize = _positionSizing.Calculate(
                symbolCode, signal.EntryPrice, signal.StopLoss,
                _pnlTracker.GetConsecutiveLosses(), _pnlTracker.GetNetPnLPoints());

            var trade = new Domain.Entities.TradeJournal
            {
                SymbolId = symbol.Id,
                Direction = direction,
                EntryPrice = signal.EntryPrice,
                StopLoss = signal.StopLoss,
                Target1 = signal.Target1,
                Target2 = signal.Target2,
                Quantity = posSize.Quantity,
                Status = TradeStatus.Open,
                SetupUsed = signal.Setup.ToString(),
                Notes = $"Auto-created from signal. Setup: {signal.Setup}, Score: {signal.ConfidenceScore:F0}%",
                EntryTime = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            };

            await _unitOfWork.TradeJournalRepository.AddAsync(trade);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation(
                "AUTO-TRADE created: {Symbol} {Direction} @ {Entry} | SL: {SL} | T1: {T1} | Setup: {Setup} | Qty: {Qty}",
                symbolCode, direction, signal.EntryPrice, signal.StopLoss, signal.Target1,
                signal.Setup, posSize.Quantity);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to auto-create trade for {Symbol}. Signal still valid.", symbolCode);
            // Don't throw — signal was already broadcast, trade creation failure is recoverable
        }
    }

    /// <summary>
    /// Record a completed trade result into the P&L tracker and broadcast update.
    /// Call this when a trade exits (SL hit, target hit, or manual close).
    /// 
    /// This is the BRIDGE between signal generation and P&L tracking.
    /// Without calling this, the P&L widget stays at zero.
    /// </summary>
    public async Task RecordTradeResultAsync(
        string symbolCode,
        SetupType setup,
        SignalType signalType,
        decimal entryPrice,
        decimal exitPrice,
        int lots,
        string exitReason)
    {
        try
        {
            var lotSize = symbolCode.ToUpper() switch
            {
                "NIFTY" => 65,
                "BANKNIFTY" => 35,
                "SENSEX" => 20,
                _ => 65
            };

            var qty = lots * lotSize;
            var pnlPoints = signalType == SignalType.BuyCall
                ? exitPrice - entryPrice
                : entryPrice - exitPrice;
            var pnlAmount = pnlPoints * qty;

            // Record in tracker
            _pnlTracker.RecordTrade(new TradeRecord
            {
                Symbol = symbolCode,
                Setup = setup,
                SignalType = signalType,
                EntryPrice = entryPrice,
                ExitPrice = exitPrice,
                PnLPoints = pnlPoints,
                PnLAmount = pnlAmount,
                Quantity = qty,
                Lots = lots,
                EntryTime = DateTime.UtcNow.AddMinutes(-15), // Approximate
                ExitTime = DateTime.UtcNow,
                ExitReason = exitReason
            });

            // Broadcast updated P&L to dashboard
            var pnlSummary = _pnlTracker.GetDailySummary();
            await _eventBroadcaster.BroadcastPnLUpdateAsync(pnlSummary);

            _logger.LogInformation(
                "Trade recorded: {Symbol} {Setup} | {PnL:+0;-0} pts (₹{Amount:+0;-0}) | Daily: {DailyPnL:+0;-0} pts | {Wins}W {Losses}L",
                symbolCode, setup, pnlPoints, pnlAmount,
                pnlSummary.NetPnLPoints, pnlSummary.WinningTrades, pnlSummary.LosingTrades);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error recording trade result for {Symbol}", symbolCode);
        }
    }

    public async Task<SignalEngineResult> EvaluateAllSetupsAsync(
        string symbolCode,
        Candle latestCandle,
        DailyData dailyData,
        MarketContext context)
    {
        var candles = new List<Candle> { latestCandle };
        return await GenerateSignalsAsync(symbolCode, candles, dailyData, context);
    }

    public async Task<SignalResult> GenerateBestSignalAsync(string symbolCode)
    {
        var signals = await _cacheService.GetSignalsAsync(symbolCode);
        var bestSignal = signals.FirstOrDefault(s => s.IsRecommended);

        if (bestSignal == null)
        {
            return new SignalResult
            {
                Symbol = symbolCode,
                SignalType = SignalType.NoTrade,
                Reason = "No high-probability signal found"
            };
        }

        return new SignalResult
        {
            Symbol = symbolCode,
            SignalType = bestSignal.SignalType,
            Setup = bestSignal.Setup,
            SetupName = bestSignal.Setup.ToString(),
            EntryPrice = bestSignal.EntryPrice,
            StopLoss = bestSignal.StopLoss,
            Target1 = bestSignal.Target1,
            Target2 = bestSignal.Target2,
            RiskRewardRatio = bestSignal.RiskReward,
            ConfidenceScore = bestSignal.ConfidenceScore,
            ProbabilityScore = bestSignal.ProbabilityScore,
            Reason = bestSignal.Reason,
            GeneratedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            IsRecommended = bestSignal.IsRecommended,
            Rank = bestSignal.Rank
        };
    }

    public async Task<Signal?> GetBestSignalAsync(string symbolCode)
    {
        var signals = await _cacheService.GetSignalsAsync(symbolCode);
        var best = signals.FirstOrDefault(s => s.IsRecommended);
        if (best == null) return null;

        return new Signal
        {
            Setup = best.Setup,
            SignalType = best.SignalType,
            EntryPrice = best.EntryPrice,
            StopLoss = best.StopLoss,
            Target1 = best.Target1,
            Target2 = best.Target2,
            RiskRewardRatio = best.RiskReward,
            ConfidenceScore = best.ConfidenceScore,
            ProbabilityScore = best.ProbabilityScore,
            Reason = best.Reason,
            GeneratedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            IsRecommended = best.IsRecommended,
            Rank = best.Rank
        };
    }
}
