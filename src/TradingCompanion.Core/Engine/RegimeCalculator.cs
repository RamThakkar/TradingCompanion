using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Calculates market regime based on monthly data.
/// Uses 4 factors: Monthly Range %, ADX Average, EMA Percentage, VIX Average.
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

            var scorecard = await CalculateMonthlyScorecardAsync(symbolCode, dailyData, vixData);
            return scorecard.Regime;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating regime for {Symbol}", symbolCode);
            return MarketRegime.Choppy;
        }
    }

    public async Task<RegimeScore> CalculateMonthlyScorecardAsync(
        string symbolCode,
        DateTime monthEndDate)
    {
        // This overload is called when we don't have data in hand.
        // Return a cached value or a default.
        var cachedRegime = await _cacheService.GetRegimeAsync(symbolCode);

        return new RegimeScore
        {
            TotalScore = 0,
            Regime = cachedRegime ?? MarketRegime.Choppy,
            MonthlyRangePercent = 0,
            ADXAverage = 0,
            EMAPercentage = 0,
            VIXAverage = 0,
            IsValid = cachedRegime != null
        };
    }

    /// <summary>
    /// Calculate regime from actual data (the real implementation)
    /// </summary>
    private async Task<RegimeScore> CalculateMonthlyScorecardAsync(
        string symbolCode,
        IReadOnlyList<DailyData> dailyData,
        IReadOnlyList<IndiaVIX> vixData)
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
            if (dailyData.Count < 5) return score;

            // ===== Factor 1: Monthly Range % =====
            var monthHigh = dailyData.Max(d => d.High);
            var monthLow = dailyData.Min(d => d.Low);
            var monthMid = (monthHigh + monthLow) / 2;
            score.MonthlyRangePercent = monthMid > 0
                ? (monthHigh - monthLow) / monthMid * 100
                : 0;

            // ===== Factor 2: ADX Average =====
            var adxValues = dailyData.Where(d => d.ADX14 > 0).Select(d => d.ADX14).ToList();
            score.ADXAverage = adxValues.Any() ? adxValues.Average() : 25;

            // ===== Factor 3: EMA Percentage (days price above EMA20) =====
            var daysAboveEMA = dailyData.Count(d => d.Close > d.EMA20 && d.EMA20 > 0);
            score.EMAPercentage = dailyData.Count > 0
                ? (decimal)daysAboveEMA / dailyData.Count * 100
                : 50;

            // ===== Factor 4: VIX Average =====
            if (vixData.Any())
            {
                score.VIXAverage = vixData.Average(v => v.Close);
            }
            else
            {
                // Fallback: use a neutral value
                score.VIXAverage = 20;
            }

            // ===== SCORING =====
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

            // Factor 3: EMA Percentage (> 70% one side = Trending, 40-60% = Choppy)
            if (score.EMAPercentage > 70)
                regimeScore += 1;
            else if (score.EMAPercentage < 30)
                regimeScore += 1; // Strong bearish trend
            else if (score.EMAPercentage >= 40 && score.EMAPercentage <= 60)
                regimeScore -= 1; // Choppy (50/50)

            // Factor 4: VIX Average (> 25 = High Vol, < 18 = Low Vol)
            if (score.VIXAverage > 25)
                regimeScore += 2;
            else if (score.VIXAverage < 18)
                regimeScore -= 1;

            score.TotalScore = regimeScore;

            // ===== DETERMINE REGIME =====
            if (score.VIXAverage > 35)
            {
                score.Regime = MarketRegime.Crisis;
            }
            else if (score.MonthlyRangePercent < 4 && score.EMAPercentage > 40 && score.EMAPercentage < 60)
            {
                score.Regime = MarketRegime.Squeeze;
            }
            else if (regimeScore >= 3)
            {
                score.Regime = score.EMAPercentage > 50
                    ? MarketRegime.TrendingBullish
                    : MarketRegime.TrendingBearish;
            }
            else if (regimeScore >= 2 && score.VIXAverage > 22)
            {
                score.Regime = MarketRegime.HighVolatility;
            }
            else if (regimeScore <= -2)
            {
                score.Regime = MarketRegime.Choppy;
            }
            else
            {
                // Default: look at EMA direction
                score.Regime = score.EMAPercentage > 60
                    ? MarketRegime.TrendingBullish
                    : score.EMAPercentage < 40
                        ? MarketRegime.TrendingBearish
                        : MarketRegime.Choppy;
            }

            score.IsValid = true;

            _logger.LogInformation(
                "Regime for {Symbol}: {Regime} (Score: {Score}, Range: {Range:F1}%, ADX: {ADX:F1}, EMA%: {EMA:F0}, VIX: {VIX:F1})",
                symbolCode, score.Regime, regimeScore,
                score.MonthlyRangePercent, score.ADXAverage, score.EMAPercentage, score.VIXAverage);

            // Cache the regime
            await _cacheService.SetRegimeAsync(symbolCode, score.Regime);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error calculating monthly scorecard for {Symbol}", symbolCode);
        }

        return score;
    }

    public async Task<bool> ShouldUpdateRegimeAsync(string symbolCode)
    {
        var cached = await _cacheService.GetRegimeAsync(symbolCode);
        if (cached == null) return true;

        var today = DateTime.UtcNow.Date;

        // Update on last day of month
        var lastDayOfMonth = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1);
        if (today == lastDayOfMonth)
            return true;

        // Update every Friday
        if (today.DayOfWeek == DayOfWeek.Friday)
            return true;

        return false;
    }

    public async Task SaveRegimeAsync(RegimeLog regimeLog)
    {
        await _cacheService.SetRegimeAsync(regimeLog.Symbol?.Code ?? string.Empty, regimeLog.Regime);
        _logger.LogInformation("Regime saved for {Symbol}: {Regime}", regimeLog.Symbol?.Code, regimeLog.Regime);
    }
}
