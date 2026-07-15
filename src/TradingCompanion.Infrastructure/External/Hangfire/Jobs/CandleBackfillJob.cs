using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Infrastructure.External.AngelOne;
using TradingCompanion.Infrastructure.External.AngelOne;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Orchestrates historical candle backfill from Angel One.
/// 
/// Design:
/// - The main ExecuteAsync() enqueues independent Hangfire background jobs per symbol+timeframe.
/// - Each BackfillSymbolTimeframeAsync() runs independently, can be retried, doesn't block others.
/// - Data is fetched in chunks (per API limits) and stored immediately (no RAM accumulation).
/// - Duplicate prevention: checks DB before inserting each batch.
/// - Incremental: resumes from last stored candle timestamp.
/// 
/// Schedule: Runs daily at 8:30 AM IST (before market open).
/// First run: full 3-year backfill. Subsequent runs: incremental only.
/// </summary>
public class CandleBackfillJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IBackgroundJobClient _backgroundJobClient;
    private readonly ILogger<CandleBackfillJob> _logger;

    public CandleBackfillJob(
        IServiceScopeFactory scopeFactory,
        IBackgroundJobClient backgroundJobClient,
        ILogger<CandleBackfillJob> logger)
    {
        _scopeFactory = scopeFactory;
        _backgroundJobClient = backgroundJobClient;
        _logger = logger;
    }

    /// <summary>
    /// Main entry point (called by Hangfire scheduler).
    /// Enqueues separate background jobs for each symbol + timeframe combination.
    /// </summary>
    [AutomaticRetry(Attempts = 2)]
    public async Task ExecuteAsync()
    {
        _logger.LogInformation("CandleBackfillJob: Enqueueing backfill tasks for all active symbols");

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var symbols = await unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

        foreach (var symbol in symbols)
        {
            // Enqueue each symbol+timeframe as independent background job
            // They run in parallel and can retry independently
            _backgroundJobClient.Enqueue(() =>
                BackfillSymbolTimeframeAsync(symbol.Code, symbol.AngelOneToken, symbol.Exchange, symbol.Id, TimeFrame.Daily, 3, 0));

            _backgroundJobClient.Enqueue(() =>
                BackfillSymbolTimeframeAsync(symbol.Code, symbol.AngelOneToken, symbol.Exchange, symbol.Id, TimeFrame.FifteenMinute, 1, 0));

            _backgroundJobClient.Enqueue(() =>
                BackfillSymbolTimeframeAsync(symbol.Code, symbol.AngelOneToken, symbol.Exchange, symbol.Id, TimeFrame.FiveMinute, 0, 6));

            _backgroundJobClient.Enqueue(() =>
                BackfillSymbolTimeframeAsync(symbol.Code, symbol.AngelOneToken, symbol.Exchange, symbol.Id, TimeFrame.OneMinute, 0, 3));

            _logger.LogInformation("CandleBackfillJob: Enqueued 4 backfill tasks for {Symbol}", symbol.Code);
        }

        // Also backfill FUTURES volume for last 60 days (updates Volume column on existing candles)
        var expiryService = scope.ServiceProvider.GetRequiredService<ExpiryService>();
        var futuresTokens = expiryService.GetFuturesTokens();

        foreach (var symbol in symbols)
        {
            if (futuresTokens.TryGetValue(symbol.Code, out var futInfo) && !string.IsNullOrEmpty(futInfo.token))
            {
                // Futures volume backfill for 5-min and 15-min (most useful for signal engine)
                _backgroundJobClient.Enqueue(() =>
                    BackfillFuturesVolumeAsync(symbol.Code, futInfo.token, futInfo.exchange, symbol.Id, TimeFrame.FiveMinute, 60));

                _backgroundJobClient.Enqueue(() =>
                    BackfillFuturesVolumeAsync(symbol.Code, futInfo.token, futInfo.exchange, symbol.Id, TimeFrame.FifteenMinute, 60));

                _backgroundJobClient.Enqueue(() =>
                    BackfillFuturesVolumeAsync(symbol.Code, futInfo.token, futInfo.exchange, symbol.Id, TimeFrame.Daily, 60));

                _logger.LogInformation("CandleBackfillJob: Enqueued futures volume backfill for {Symbol} (token: {Token})",
                    symbol.Code, futInfo.token);
            }
        }
    }

    /// <summary>
    /// Backfill a single symbol + timeframe combination.
    /// Runs as an independent Hangfire background job.
    /// 
    /// Key features:
    /// - Resumes from last stored candle (incremental)
    /// - Processes data in chunks (no RAM buildup)
    /// - Deduplicates before inserting each batch
    /// - Logs progress periodically
    /// </summary>
    [AutomaticRetry(Attempts = 3)]
    [Queue("data-fetch")]
    public async Task BackfillSymbolTimeframeAsync(
        string symbolCode,
        string angelOneToken,
        string exchange,
        long symbolId,
        TimeFrame timeFrame,
        int yearsBack,
        int monthsBack)
    {
        _logger.LogInformation(
            "BackfillSymbolTimeframe: Starting {Symbol} {TimeFrame} (lookback: {Years}y {Months}m)",
            symbolCode, timeFrame, yearsBack, monthsBack);

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var historicalService = scope.ServiceProvider.GetRequiredService<AngelOneHistoricalService>();

        try
        {
            // Determine start date: resume from last stored candle or go back N years/months
            var latestCandle = await unitOfWork.CandleRepository.GetLatestCandleAsync(symbolCode, timeFrame);

            DateTime fromDate;
            if (latestCandle != null)
            {
                fromDate = latestCandle.Timestamp.AddMinutes(1);
                _logger.LogInformation(
                    "BackfillSymbolTimeframe: Incremental mode for {Symbol} {TimeFrame}, resuming from {From:yyyy-MM-dd HH:mm}",
                    symbolCode, timeFrame, fromDate);
            }
            else
            {
                fromDate = DateTime.Now.AddYears(-yearsBack).AddMonths(-monthsBack);
                _logger.LogInformation(
                    "BackfillSymbolTimeframe: Full backfill for {Symbol} {TimeFrame}, starting from {From:yyyy-MM-dd}",
                    symbolCode, timeFrame, fromDate);
            }

            var toDate = DateTime.Now;

            if (fromDate >= toDate)
            {
                _logger.LogInformation("BackfillSymbolTimeframe: {Symbol} {TimeFrame} is up to date, nothing to fetch",
                    symbolCode, timeFrame);
                return;
            }

            var totalStored = 0;
            var totalDuplicatesSkipped = 0;

            // Fetch in chunks and store immediately (callback pattern - no RAM accumulation)
            await historicalService.FetchCandlesInChunksAsync(
                symbolId, angelOneToken, exchange, timeFrame, fromDate, toDate,
                onChunkReceived: async (chunk) =>
                {
                    var (stored, skipped) = await StoreChunkWithDeduplicationAsync(unitOfWork, symbolCode, timeFrame, chunk);
                    totalStored += stored;
                    totalDuplicatesSkipped += skipped;
                });

            _logger.LogInformation(
                "BackfillSymbolTimeframe: Completed {Symbol} {TimeFrame} | Stored: {Stored} | Duplicates skipped: {Skipped}",
                symbolCode, timeFrame, totalStored, totalDuplicatesSkipped);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "BackfillSymbolTimeframe: Failed for {Symbol} {TimeFrame}. Will retry.",
                symbolCode, timeFrame);
            throw; // Hangfire will retry
        }
    }

    /// <summary>
    /// <summary>
    /// Backfill FUTURES VOLUME — fetches historical candles from futures contract
    /// and updates Volume column on existing spot candles.
    /// Only current month's contract available (~30-60 days back).
    /// </summary>
    [AutomaticRetry(Attempts = 3)]
    [Queue("data-fetch")]
    public async Task BackfillFuturesVolumeAsync(
        string symbolCode,
        string futuresToken,
        string futuresExchange,
        long symbolId,
        TimeFrame timeFrame,
        int daysBack)
    {
        _logger.LogInformation(
            "FuturesVolumeBackfill: {Symbol} {TimeFrame} (last {Days} days, token: {Token})",
            symbolCode, timeFrame, daysBack, futuresToken);

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var historicalService = scope.ServiceProvider.GetRequiredService<AngelOneHistoricalService>();

        try
        {
            var fromDate = DateTime.Now.AddDays(-daysBack);
            var toDate = DateTime.Now;
            var totalUpdated = 0;

            await historicalService.FetchCandlesInChunksAsync(
                symbolId, futuresToken, futuresExchange, timeFrame, fromDate, toDate,
                onChunkReceived: async (chunk) =>
                {
                    foreach (var futuresCandle in chunk)
                    {
                        if (futuresCandle.Volume <= 0) continue;

                        // Update matching spot candle's Volume
                        var updated = await unitOfWork.CandleRepository.UpdateVolumeAsync(
                            symbolId, timeFrame, futuresCandle.Timestamp, futuresCandle.Volume);

                        if (updated) totalUpdated++;
                    }

                    if (totalUpdated > 0)
                        await unitOfWork.SaveChangesAsync();
                });

            _logger.LogInformation(
                "FuturesVolumeBackfill: {Symbol} {TimeFrame} done — updated {Count} candles with volume",
                symbolCode, timeFrame, totalUpdated);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "FuturesVolumeBackfill failed: {Symbol} {TimeFrame}", symbolCode, timeFrame);
            throw;
        }
    }

    /// Store a chunk of candles with duplicate prevention.
    /// BUG 5 FIX: Uses batch GetExistingTimestampsAsync (1 query per chunk)
    /// instead of per-candle HasCandleAsync (N queries per chunk).
    /// </summary>
    private async Task<(int stored, int skipped)> StoreChunkWithDeduplicationAsync(
        IUnitOfWork unitOfWork,
        string symbolCode,
        TimeFrame timeFrame,
        List<Candle> chunk)
    {
        if (!chunk.Any()) return (0, 0);

        // Get symbolId once for the entire chunk
        var symbolEntity = await unitOfWork.SymbolRepository.GetByCodeAsync(symbolCode);
        if (symbolEntity == null) return (0, chunk.Count);

        // ONE batch query to get all existing timestamps in this chunk's range
        var minTimestamp = chunk.Min(c => c.Timestamp);
        var maxTimestamp = chunk.Max(c => c.Timestamp);
        var existingTimestamps = await unitOfWork.CandleRepository
            .GetExistingTimestampsAsync(symbolEntity.Id, timeFrame, minTimestamp, maxTimestamp);

        var newCandles = new List<Candle>();
        var skipped = 0;

        foreach (var candle in chunk)
        {
            if (existingTimestamps.Contains(candle.Timestamp))
            {
                skipped++;
                continue;
            }
            newCandles.Add(candle);
        }

        if (newCandles.Count > 0)
        {
            // Store in batches of 200 to avoid large transactions
            const int batchSize = 200;
            for (var i = 0; i < newCandles.Count; i += batchSize)
            {
                var batch = newCandles.Skip(i).Take(batchSize);
                await unitOfWork.CandleRepository.AddCandlesAsync(batch);
                try
                {
                    await unitOfWork.SaveChangesAsync();
                }
                catch (Microsoft.EntityFrameworkCore.DbUpdateException)
                {
                    // Race condition with WebSocket service — duplicate key.
                    // Skip this batch and continue (some candles may already exist).
                    _logger.LogWarning("BackfillJob: Duplicate key in batch — WebSocket likely inserted same candles. Continuing.");
                }
            }
        }

        return (newCandles.Count, skipped);
    }
}
