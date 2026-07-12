using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Infrastructure.External.AngelOne;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Fetches historical India VIX data from Angel One Historical API.
/// 
/// India VIX Token: 99926004 (NSE index)
/// Exchange: NSE (exchangeType = 1)
/// Interval: ONE_DAY
/// 
/// Schedule: Runs daily at 9:20 AM IST (after market opens, VIX starts updating)
/// First run: Backfills 1 year of VIX history
/// Subsequent runs: Incremental (fetches only new days)
/// 
/// This ensures:
/// - Analysis page always has VIX data (even weekends)
/// - Regime Calculator has VIX history for regime detection
/// - Weekly/Monthly analysis shows VIX trend
/// </summary>
public class VIXBackfillJob
{
    private const string VIX_TOKEN = "99926004";
    private const string VIX_EXCHANGE = "NSE";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VIXBackfillJob> _logger;

    public VIXBackfillJob(
        IServiceScopeFactory scopeFactory,
        ILogger<VIXBackfillJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [global::Hangfire.AutomaticRetry(Attempts = 3)]
    public async Task ExecuteAsync()
    {
        _logger.LogInformation("VIX Backfill Job started");

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var historicalService = scope.ServiceProvider.GetRequiredService<AngelOneHistoricalService>();

        try
        {
            // Determine start date: resume from last stored VIX or go back 1 year
            var latestVix = await unitOfWork.VIXRepository.GetLatestAsync();

            DateTime fromDate;
            if (latestVix != null)
            {
                fromDate = latestVix.Date.AddDays(1);
                _logger.LogInformation("VIX incremental fetch from {Date:yyyy-MM-dd}", fromDate);
            }
            else
            {
                fromDate = DateTime.Now.AddYears(-1);
                _logger.LogInformation("VIX full backfill from {Date:yyyy-MM-dd} (1 year)", fromDate);
            }

            var toDate = DateTime.Now;

            if (fromDate >= toDate)
            {
                _logger.LogInformation("VIX data is up to date, nothing to fetch");
                return;
            }

            // Fetch VIX candles from Angel One (same API as index candles)
            var totalStored = 0;

            await historicalService.FetchCandlesInChunksAsync(
                symbolId: 0, // Not stored as a Candle entity — we parse manually
                angelOneToken: VIX_TOKEN,
                exchange: VIX_EXCHANGE,
                timeFrame: Domain.Enums.TimeFrame.Daily,
                fromDate: fromDate,
                toDate: toDate,
                onChunkReceived: async (chunk) =>
                {
                    foreach (var candle in chunk)
                    {
                        // Check if this date already exists
                        var existing = await unitOfWork.VIXRepository.GetByDateAsync(candle.Timestamp.Date);
                        if (existing != null) continue;

                        var vixEntry = new IndiaVIX
                        {
                            Date = candle.Timestamp.Date,
                            Open = candle.Open,
                            High = candle.High,
                            Low = candle.Low,
                            Close = candle.Close,
                            IsActive = true,
                            CreatedAt = DateTime.UtcNow
                        };

                        await unitOfWork.Repository<IndiaVIX>().AddAsync(vixEntry);
                        totalStored++;
                    }

                    if (totalStored > 0)
                    {
                        try
                        {
                            await unitOfWork.SaveChangesAsync();
                        }
                        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
                        {
                            _logger.LogDebug("VIX duplicate date — skipping");
                        }
                    }
                });

            _logger.LogInformation("VIX Backfill complete: {Count} new records stored", totalStored);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VIX Backfill Job failed");
            throw; // Hangfire will retry
        }
    }
}
