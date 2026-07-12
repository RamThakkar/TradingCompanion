using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Dynamic probability scoring based on historical performance
/// </summary>
public class ProbabilityEngine : IProbabilityEngine
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<ProbabilityEngine> _logger;

    public ProbabilityEngine(
        IUnitOfWork unitOfWork,
        IRedisCacheService cacheService,
        ILogger<ProbabilityEngine> logger)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _logger = logger;
    }

    public async Task<ProbabilityScore> CalculateProbabilityAsync(
        string symbolCode,
        SetupType setup,
        MarketContext context)
    {
        var score = new ProbabilityScore
        {
            Setup = setup,
            TotalSignals = 0,
            AvgRiskReward = 0,
            Recommendation = "Normal"
        };

        try
        {
            // Get historical accuracy data
            var accuracy6M = await _unitOfWork.PerformanceRepository.GetSetupAccuracyAsync(setup.ToString(), 6);
            var accuracy12M = await _unitOfWork.PerformanceRepository.GetSetupAccuracyAsync(setup.ToString(), 12);

            // Base Win Rate (from setup definition)
            var baseWinRate = GetBaseWinRate(setup);

            // Recent Win Rate (6 months)
            score.RecentWinRate6M = accuracy6M?.WinRate ?? baseWinRate;
            score.RecentWinRate12M = accuracy12M?.WinRate ?? baseWinRate;

            // Current Month Win Rate (if available)
            var currentMonthAccuracy = await GetCurrentMonthAccuracyAsync(setup.ToString());
            score.CurrentMonthWinRate = currentMonthAccuracy?.WinRate ?? score.RecentWinRate6M;

            // Total signals
            score.TotalSignals = accuracy6M?.TotalSignals ?? 0;

            // Calculate Final Score (weighted average)
            score.BaseWinRate = baseWinRate;

            // Weights: Base (30%), Recent6M (25%), Recent12M (25%), CurrentMonth (20%)
            var weightedScore = (baseWinRate * 0.30m) +
                                (score.RecentWinRate6M * 0.25m) +
                                (score.RecentWinRate12M * 0.25m) +
                                (score.CurrentMonthWinRate * 0.20m);

            score.FinalScore = Math.Min(100, weightedScore);

            // Add regime adjustment
            score.FinalScore = ApplyRegimeAdjustment(score.FinalScore, setup, context);

            // Add time adjustment
            score.FinalScore = ApplyTimeAdjustment(score.FinalScore, setup, context);

            // Add confidence boost for setups with > 100 signals
            if (score.TotalSignals >= 100)
                score.FinalScore = Math.Min(100, score.FinalScore + 2);

            // Add penalty for setups with < 20 signals (unreliable)
            if (score.TotalSignals > 0 && score.TotalSignals < 20)
                score.FinalScore = Math.Max(0, score.FinalScore - 5);

            // Average Risk Reward
            score.AvgRiskReward = accuracy6M?.AvgRiskReward ?? 1.5m;

            // Recommendation based on score
            if (score.FinalScore >= 75)
                score.Recommendation = "High Confidence";
            else if (score.FinalScore >= 60)
                score.Recommendation = "Normal";
            else if (score.FinalScore >= 45)
                score.Recommendation = "Low Confidence - Reduce Size";
            else
                score.Recommendation = "Avoid - Very Low Probability";

            score.FinalScore = Math.Round(score.FinalScore, 2);

            _logger.LogDebug("Probability for {Setup}: {Score}% ({Recommendation})",
                setup, score.FinalScore, score.Recommendation);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating probability for {Setup}", setup);
            score.FinalScore = GetBaseWinRate(setup);
            score.Recommendation = "Normal (Fallback)";
        }

        return score;
    }

    private decimal GetBaseWinRate(SetupType setup)
    {
        return setup switch
        {
            SetupType.Setup1_OpeningRangeBreakout => 65m,
            SetupType.Setup2_GapFillScalp => 70m,
            SetupType.Setup3_930RejectionWick => 68m,
            SetupType.Setup4_10AMBreakout => 58m,
            SetupType.Setup5_20EMAPullback => 70m,
            SetupType.Setup6_VWAPReclaim => 78m,
            SetupType.Setup7_TrendDayBreakout => 72m,
            SetupType.Setup8_LunchBreakRange => 62m,
            SetupType.Setup9_2PMReversal => 68m,
            SetupType.Setup10_ClosingMomentum => 60m,
            SetupType.Setup11_ExpiryBreakout => 68m,
            SetupType.Setup12_ExpiryPin => 72m,
            SetupType.Setup13_OversoldGapRecovery => 87m,
            SetupType.Setup14_WeeklyPivotTrap => 84m,
            SetupType.Setup15_MonthlyExpiryPin => 81m,
            _ => 65m
        };
    }

    private decimal ApplyRegimeAdjustment(decimal score, SetupType setup, MarketContext context)
    {
        // Check if setup matches current regime
        var regimeMatch = setup switch
        {
            SetupType.Setup6_VWAPReclaim => context.Regime == MarketRegime.HighVolatility,
            SetupType.Setup13_OversoldGapRecovery => context.Regime == MarketRegime.HighVolatility,
            SetupType.Setup14_WeeklyPivotTrap => context.Regime == MarketRegime.Choppy,
            SetupType.Setup4_10AMBreakout => context.Regime == MarketRegime.TrendingBullish || context.Regime == MarketRegime.TrendingBearish,
            SetupType.Setup7_TrendDayBreakout => context.Regime == MarketRegime.TrendingBullish || context.Regime == MarketRegime.TrendingBearish,
            _ => true
        };

        return regimeMatch ? Math.Min(100, score + 8) : Math.Max(0, score - 10);
    }

    private decimal ApplyTimeAdjustment(decimal score, SetupType setup, MarketContext context)
    {
        var now = DateTime.Now;
        var timeOfDay = now.TimeOfDay;

        // Check if setup is time-appropriate
        bool isTimeMatch = setup switch
        {
            SetupType.Setup1_OpeningRangeBreakout => timeOfDay >= new TimeSpan(9, 30, 0) && timeOfDay <= new TimeSpan(9, 45, 0),
            SetupType.Setup2_GapFillScalp => timeOfDay >= new TimeSpan(9, 30, 0) && timeOfDay <= new TimeSpan(10, 0, 0),
            SetupType.Setup3_930RejectionWick => timeOfDay >= new TimeSpan(9, 30, 0) && timeOfDay <= new TimeSpan(9, 45, 0),
            SetupType.Setup4_10AMBreakout => timeOfDay >= new TimeSpan(10, 15, 0) && timeOfDay <= new TimeSpan(11, 0, 0),
            SetupType.Setup7_TrendDayBreakout => timeOfDay >= new TimeSpan(10, 0, 0) && timeOfDay <= new TimeSpan(11, 30, 0),
            SetupType.Setup8_LunchBreakRange => timeOfDay >= new TimeSpan(13, 15, 0) && timeOfDay <= new TimeSpan(14, 0, 0),
            SetupType.Setup9_2PMReversal => timeOfDay >= new TimeSpan(14, 0, 0) && timeOfDay <= new TimeSpan(14, 15, 0),
            SetupType.Setup10_ClosingMomentum => timeOfDay >= new TimeSpan(14, 30, 0) && timeOfDay <= new TimeSpan(14, 35, 0),
            _ => true
        };

        return isTimeMatch ? Math.Min(100, score + 5) : Math.Max(0, score - 15);
    }

    private async Task<SetupAccuracy?> GetCurrentMonthAccuracyAsync(string setupType)
    {
        // Get accuracy for the current month
        var startOfMonth = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        // This would need to query trades from the current month
        // For now, return null to use fallback
        return await Task.FromResult<SetupAccuracy?>(null);
    }

    public async Task UpdateSetupAccuracyAsync(string setupType, bool wasSuccessful, decimal riskReward)
    {
        try
        {
            // Get existing accuracy for 6-month window
            var accuracy = await _unitOfWork.PerformanceRepository.GetSetupAccuracyAsync(setupType, 6);

            if (accuracy != null)
            {
                accuracy.TotalSignals++;
                if (wasSuccessful)
                    accuracy.SuccessfulTrades++;

                accuracy.WinRate = accuracy.TotalSignals > 0
                    ? (decimal)accuracy.SuccessfulTrades / accuracy.TotalSignals * 100
                    : 0;
                accuracy.AvgRiskReward = accuracy.TotalSignals > 1
                    ? ((accuracy.AvgRiskReward * (accuracy.TotalSignals - 1)) + riskReward) / accuracy.TotalSignals
                    : riskReward;
                accuracy.CalculatedAt = DateTime.UtcNow;
            }
            else
            {
                accuracy = new SetupAccuracy
                {
                    SetupType = setupType,
                    WindowMonths = 6,
                    TotalSignals = 1,
                    SuccessfulTrades = wasSuccessful ? 1 : 0,
                    WinRate = wasSuccessful ? 100 : 0,
                    AvgRiskReward = riskReward,
                    CalculatedAt = DateTime.UtcNow
                };
            }

            await _unitOfWork.PerformanceRepository.UpdateSetupAccuracyAsync(accuracy);
            _logger.LogDebug("Updated accuracy for {SetupType}: {WinRate}% ({TotalSignals} signals)",
                setupType, accuracy.WinRate, accuracy.TotalSignals);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating accuracy for {SetupType}", setupType);
        }
    }

    public async Task<SetupAccuracy?> GetSetupAccuracyAsync(string setupType, int windowMonths = 6)
    {
        return await _unitOfWork.PerformanceRepository.GetSetupAccuracyAsync(setupType, windowMonths);
    }

    public async Task RefreshAllAccuracyScoresAsync()
    {
        // This would recalculate all setup accuracies from the trade journal
        // For now, just log
        _logger.LogInformation("Refreshing all accuracy scores...");
        await Task.CompletedTask;
    }
}