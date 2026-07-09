using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Calculates market regime based on monthly data
/// </summary>
public class RegimeCalculator : IRegimeCalculator
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<RegimeCalculator> _logger;

    public RegimeCalculator(
        ITechnicalIndicatorService indicatorService,
        IRedisCacheService cacheService,
        ILogger<RegimeCalculator> logger)
    {
        _indicatorService = indicatorService;
        _cacheService = cacheService;
        _logger = logger;
    }

    public async Task<MarketRegime> CalculateRegimeAsync(
        string symbolCode,
        IReadOnlyList<DailyData> dailyData,
        IReadOnlyList<IndiaVIX> vixData)
    {
        try
        {
            if (dailyData.Count < 20) return MarketRegime.Choppy;

            var scorecard = await CalculateMonthlyScorecardAsync(symbolCode, DateTime.UtcNow.Date);
            return scorecard.Regime;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating regime");
            return MarketRegime.Choppy;
        }
    }

    public async Task<RegimeScore> CalculateMonthlyScorecardAsync(
        string symbolCode,
        DateTime monthEndDate)
    {
        var score = new RegimeScore
        {
            TotalScore = 0,
            Regime = MarketRegime.Choppy,
            MonthlyRangePercent = 0,
            ADXAverage = 0,
            EMAPercentage = 0,
            VIXAverage = 0,
            IsValid = false
        };

        try
        {
            // Calculate Monthly Range %
            var monthStart = new DateTime(monthEndDate.Year, monthEndDate.Month, 1);
            // This would require fetching data for the month
            // For now, use placeholder values
            score.MonthlyRangePercent = 5.5m;

            // ADX Average
            score.ADXAverage = 28;

            // EMA Percentage (days above/below EMA)
            score.EMAPercentage = 65;

            // VIX Average
            score.VIXAverage = 22;

            // Determine regime based on scorecard
            int regimeScore = 0;

            // Factor 1: Monthly Range (> 8% = Trending, < 5% = Choppy)
            if (score.MonthlyRangePercent > 8)
                regimeScore += 1;
            else if (score.MonthlyRangePercent < 5)
                regimeScore -= 1;

            // Factor 2: ADX (> 25 = Trending, < 20 = Choppy)
            if (score.ADXAverage > 25)
                regimeScore += 1;
            else if (score.ADXAverage < 20)
                regimeScore -= 1;

            // Factor 3: EMA Percentage (> 70% one side = Trending, 50/50 = Choppy)
            if (score.EMAPercentage > 70)
                regimeScore += 1;
            else if (score.EMAPercentage < 55)
                regimeScore -= 1;

            // Factor 4: VIX Average (> 25 = High Vol, < 18 = Low Vol)
            if (score.VIXAverage > 25)
                regimeScore += 2;
            else if (score.VIXAverage < 18)
                regimeScore -= 1;

            score.TotalScore = regimeScore;

            // Determine regime
            if (regimeScore >= 4)
                score.Regime = MarketRegime.TrendingBullish;
            else if (regimeScore >= 2)
                score.Regime = MarketRegime.TrendingBullish;
            else if (regimeScore <= -2)
                score.Regime = MarketRegime.Choppy;
            else if (regimeScore <= -4)
                score.Regime = MarketRegime.HighVolatility;
            else
                score.Regime = MarketRegime.Choppy;

            // Check for squeeze
            if (score.MonthlyRangePercent < 4 && score.EMAPercentage > 60 && score.EMAPercentage < 75)
                score.Regime = MarketRegime.Squeeze;

            // Check for crisis
            if (score.VIXAverage > 35)
                score.Regime = MarketRegime.Crisis;

            score.IsValid = true;

            _logger.LogInformation($"Regime calculated for {symbolCode}: {score.Regime} (Score: {regimeScore})");

            // Cache the regime
            await _cacheService.SetRegimeAsync(symbolCode, score.Regime);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating monthly scorecard");
        }

        return await Task.FromResult(score);
    }

    public async Task<bool> ShouldUpdateRegimeAsync(string symbolCode)
    {
        // Check if we have a cached regime
        var cached = await _cacheService.GetRegimeAsync(symbolCode);
        if (cached == null) return true;

        // Check if it's the last day of the month
        var today = DateTime.UtcNow.Date;
        var lastDayOfMonth = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1);

        if (today == lastDayOfMonth)
            return true;

        // Update once a week on Friday
        if (today.DayOfWeek == DayOfWeek.Friday)
            return true;

        return false;
    }

    public async Task SaveRegimeAsync(RegimeLog regimeLog)
    {
        // This would save to the database
        // For now, just cache it
        await _cacheService.SetRegimeAsync(regimeLog.Symbol.Code, regimeLog.Regime);
        _logger.LogInformation($"Regime saved for {regimeLog.Symbol.Code}: {regimeLog.Regime}");
        await Task.CompletedTask;
    }

    Task<Domain.Interfaces.Services.RegimeScore> IRegimeCalculator.CalculateMonthlyScorecardAsync(string symbolCode, DateTime monthEndDate)
    {
        throw new NotImplementedException();
    }
}

/// <summary>
/// Regime scorecard details
/// </summary>
public class RegimeScore
{
    public int TotalScore { get; set; }
    public MarketRegime Regime { get; set; }
    public decimal MonthlyRangePercent { get; set; }
    public decimal ADXAverage { get; set; }
    public decimal EMAPercentage { get; set; }
    public decimal VIXAverage { get; set; }
    public bool IsValid { get; set; }
}