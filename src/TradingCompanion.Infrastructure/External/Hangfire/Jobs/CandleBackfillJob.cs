using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Interfaces;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

public class CandleBackfillJob
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<CandleBackfillJob> _logger;

    public CandleBackfillJob(
        IUnitOfWork unitOfWork,
        ILogger<CandleBackfillJob> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        _logger.LogDebug("🔄 Candle Backfill Job running at {Time}", DateTime.Now);

        try
        {
            // TODO: Implement candle backfill logic
            _logger.LogDebug("✅ Candle Backfill Job completed at {Time}", DateTime.Now);
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "❌ Candle Backfill Job failed");
        }
    }
}
