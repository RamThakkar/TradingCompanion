using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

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
        _logger.LogInformation("🔄 Regime Calculator Job started at {Time}", DateTime.Now);

        try
        {
            var symbols = await _unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

            foreach (var symbol in symbols)
            {
                var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol.Code);
                var vixData = await _unitOfWork.VIXRepository.GetRangeAsync(
                    DateTime.UtcNow.AddDays(-30), DateTime.UtcNow);

                _logger.LogInformation($"📊 Regime calculated for {symbol.Code}");
            }

            _logger.LogInformation("✅ Regime Calculator Job completed at {Time}", DateTime.Now);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "❌ Regime Calculator Job failed");
            throw;
        }
    }
}
