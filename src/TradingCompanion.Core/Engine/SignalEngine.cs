using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Setups;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Core signal generation engine - orchestrates all 27 setups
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

    public Task<SignalEngineResult> GenerateSignalsAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        _logger.LogInformation($"Generating signals for {symbolCode} at {DateTime.Now:HH:mm:ss}");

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
                var evaluation = setup.EvaluateAsync(symbolCode, candles, dailyData, context).Result;
                if (evaluation != null && evaluation.IsTriggered)
                {
                    var probability = _probabilityEngine.CalculateProbabilityAsync(
                        symbolCode,
                        evaluation.Setup,
                        context).Result;

                    evaluation.ProbabilityScore = probability.FinalScore;
                    evaluation.ConfidenceScore = (evaluation.ConfidenceScore + probability.FinalScore) / 2;
                    result.AllSignals.Add(evaluation);

                    _logger.LogDebug($"Setup {evaluation.Setup} triggered with score: {evaluation.ProbabilityScore}%");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error evaluating setup {setup.Type}");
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

            _cacheService.SetSignalsAsync(symbolCode, ranked).Wait();

            _logger.LogInformation($"Generated {ranked.Count} signals for {symbolCode}. Best: {ranked.First().Setup} ({ranked.First().ProbabilityScore}%)");
        }

        return Task.FromResult(result);
    }

    public Task<SignalEngineResult> EvaluateAllSetupsAsync(
        string symbolCode,
        Candle latestCandle,
        DailyData dailyData,
        MarketContext context)
    {
        var candles = new List<Candle> { latestCandle };
        return GenerateSignalsAsync(symbolCode, candles, dailyData, context);
    }

    /// <summary>
    /// Generate the best signal and broadcast it
    /// </summary>
    public async Task<SignalResult> GenerateBestSignalAsync(string symbolCode)
    {
        _logger.LogInformation($"Generating best signal for {symbolCode} at {DateTime.Now:HH:mm:ss}");

        try
        {
            var signals = await _cacheService.GetSignalsAsync(symbolCode);
            var bestSignal = signals.FirstOrDefault(s => s.IsRecommended);

            if (bestSignal == null)
            {
                _logger.LogDebug($"No recommended signal found for {symbolCode}");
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

            // ✅ Broadcast via EventBroadcaster
            await _eventBroadcaster.BroadcastSignalAsync(symbolCode, result);
            _logger.LogInformation($"📢 Broadcasted signal: {result.SignalType} for {symbolCode} at {result.EntryPrice}");

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error generating best signal for {symbolCode}");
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
            SymbolId = await GetSymbolIdAsync(symbolCode),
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

    private async Task<long> GetSymbolIdAsync(string symbolCode)
    {
        return await Task.FromResult(1L);
    }
}
