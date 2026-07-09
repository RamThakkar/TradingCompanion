using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Setups;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Models;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Core signal generation engine - orchestrates all setups, ranks by probability, broadcasts best signal.
/// </summary>
public class SignalEngine : ISignalEngine
{
    private readonly IEnumerable<SetupBase> _setups;
    private readonly IProbabilityEngine _probabilityEngine;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<SignalEngine> _logger;
    private readonly IEventBroadcaster _eventBroadcaster;

    public SignalEngine(
        IEnumerable<SetupBase> setups,
        IProbabilityEngine probabilityEngine,
        IRedisCacheService cacheService,
        ILogger<SignalEngine> logger,
        IEventBroadcaster eventBroadcaster)
    {
        _setups = setups.OrderBy(s => s.Priority);
        _probabilityEngine = probabilityEngine;
        _cacheService = cacheService;
        _logger = logger;
        _eventBroadcaster = eventBroadcaster;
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

        foreach (var setup in _setups)
        {
            try
            {
                var evaluation = await setup.EvaluateAsync(symbolCode, candles, dailyData, context);

                if (evaluation != null && evaluation.IsTriggered)
                {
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

            await _cacheService.SetSignalsAsync(symbolCode, ranked);

            _logger.LogInformation(
                "Generated {Count} signals for {Symbol}. Best: {Setup} ({Score}%)",
                ranked.Count, symbolCode, ranked.First().Setup, ranked.First().ProbabilityScore);
        }
        else
        {
            _logger.LogDebug("No signals triggered for {Symbol}", symbolCode);
        }

        return result;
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
        _logger.LogInformation("Getting best signal for {Symbol}", symbolCode);

        try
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

            var result = new SignalResult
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

            await _eventBroadcaster.BroadcastSignalAsync(symbolCode, result);
            _logger.LogInformation("Broadcasted signal: {Type} for {Symbol} at {Price}",
                result.SignalType, symbolCode, result.EntryPrice);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating best signal for {Symbol}", symbolCode);
            return new SignalResult
            {
                Symbol = symbolCode,
                SignalType = SignalType.NoTrade,
                Reason = $"Error: {ex.Message}"
            };
        }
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
