using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Calculates market regime for each symbol using last 30 days of daily data + VIX.
/// Runs: weekly on Friday + last day of month.
/// Stores regime in DB (RegimeLog) + Redis cache.
/// </summary>
public class RegimeCalculatorJob
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRegimeCalculator _regimeCalculator;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<RegimeCalculatorJob> _logger;

    public RegimeCalculatorJob(
        IUnitOfWork unitOfWork,
        IRegimeCalculator regimeCalculator,
        IRedisCacheService cacheService,
        ILogger<RegimeCalculatorJob> logger)
    {
        _unitOfWork = unitOfWork;
        _regimeCalculator = regimeCalculator;
        _cacheService = cacheService;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        _logger.LogInformation("Regime Calculator Job started at {Time}", DateTime.Now);

        try
        {
            var symbols = await _unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

            foreach (var symbol in symbols)
            {
                try
                {
                    // Get last 30 days of daily data for regime calculation
                    var startDate = DateTime.UtcNow.AddDays(-30);
                    var dailyDataList = await _unitOfWork.DailyDataRepository.GetRangeAsync(
                        symbol.Code, startDate, DateTime.UtcNow);

                    // Get VIX data for the same period
                    var vixData = await _unitOfWork.VIXRepository.GetRangeAsync(startDate, DateTime.UtcNow);

                    if (dailyDataList.Count < 5)
                    {
                        _logger.LogWarning("Not enough daily data for {Symbol} ({Count} days). Skipping regime calculation.",
                            symbol.Code, dailyDataList.Count);
                        continue;
                    }

                    // Calculate regime from real data
                    var regime = await _regimeCalculator.CalculateRegimeAsync(
                        symbol.Code, dailyDataList, vixData);

                    // Save to database
                    var regimeLog = new RegimeLog
                    {
                        SymbolId = symbol.Id,
                        RegimeDate = DateTime.UtcNow.Date,
                        Regime = regime,
                        Score = 0,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    };

                    await _unitOfWork.Repository<RegimeLog>().AddAsync(regimeLog);
                    await _unitOfWork.SaveChangesAsync();

                    // Cache in Redis
                    await _cacheService.SetRegimeAsync(symbol.Code, regime);

                    _logger.LogInformation("Regime calculated for {Symbol}: {Regime}", symbol.Code, regime);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Regime calculation failed for {Symbol}. Continuing with next symbol.", symbol.Code);
                    // Don't rethrow — continue processing remaining symbols
                }
            }

            _logger.LogInformation("Regime Calculator Job completed at {Time}", DateTime.Now);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Regime Calculator Job failed (could not fetch symbols)");
            throw;
        }
    }
}
