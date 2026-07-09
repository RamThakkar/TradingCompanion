using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Infrastructure.External.AngelOne;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Backfills historical candle data from Angel One.
/// On first run: fetches 3 years of data (Daily + 15-min).
/// On subsequent runs: fetches only missing recent data.
/// 
/// Symbols: NIFTY (99926000), BANKNIFTY (99926009), SENSEX (99926002)
/// Exchange: NSE
/// </summary>
public class CandleBackfillJob
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly AngelOneHistoricalService _historicalService;
    private readonly ILogger<CandleBackfillJob> _logger;

    public CandleBackfillJob(
        IUnitOfWork unitOfWork,
        AngelOneHistoricalService historicalService,
        ILogger<CandleBackfillJob> logger)
    {
        _unitOfWork = unitOfWork;
        _historicalService = historicalService;
        _logger = logger;
    }

    /// <summary>
    /// Main entry point. Fetches missing candle data for all active symbols.
    /// </summary>
    public async Task ExecuteAsync()
    {
        _logger.LogInformation("Candle Backfill Job started at {Time}", DateTime.Now);

        try
        {
            var symbols = await _unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

            foreach (var symbol in symbols)
            {
                _logger.LogInformation("Backfilling {Symbol} (Token: {Token})...", symbol.Code, symbol.AngelOneToken);

                // 1. Fetch Daily candles (3 years = ~750 trading days)
                await BackfillTimeframeAsync(symbol.Id, symbol.AngelOneToken, "NSE",
                    TimeFrame.Daily, years: 3);

                // 2. Fetch 15-min candles (last 6 months - API limit ~200 days per request)
                await BackfillTimeframeAsync(symbol.Id, symbol.AngelOneToken, "NSE",
                    TimeFrame.FifteenMinute, years: 0, months: 6);

                // 3. Fetch 5-min candles (last 1 month)
                await BackfillTimeframeAsync(symbol.Id, symbol.AngelOneToken, "NSE",
                    TimeFrame.FiveMinute, years: 0, months: 1);

                _logger.LogInformation("Completed backfill for {Symbol}", symbol.Code);
            }

            _logger.LogInformation("Candle Backfill Job completed at {Time}", DateTime.Now);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Candle Backfill Job failed");
            throw;
        }
    }

    private async Task BackfillTimeframeAsync(
        long symbolId, string angelOneToken, string exchange,
        TimeFrame timeFrame, int years = 0, int months = 0)
    {
        try
        {
            // Determine start date: either from last stored candle or from N years/months ago
            var latestCandle = await _unitOfWork.CandleRepository.GetLatestCandleAsync(
                (await _unitOfWork.SymbolRepository.GetByCodeAsync(
                    (await _unitOfWork.SymbolRepository.GetActiveSymbolsAsync())
                    .First(s => s.Id == symbolId).Code))?.Code ?? "",
                timeFrame);

            DateTime fromDate;
            if (latestCandle != null)
            {
                // Incremental: start from last stored candle
                fromDate = latestCandle.Timestamp.AddMinutes(1);
                _logger.LogInformation("Incremental backfill for {TF}: from {From:yyyy-MM-dd HH:mm}",
                    timeFrame, fromDate);
            }
            else
            {
                // Full backfill: go back N years/months
                fromDate = DateTime.Now.AddYears(-years).AddMonths(-months);
                _logger.LogInformation("Full backfill for {TF}: from {From:yyyy-MM-dd}", timeFrame, fromDate);
            }

            var toDate = DateTime.Now;

            // For intraday, only fetch during market hours (9:15 - 15:30 IST)
            if (timeFrame != TimeFrame.Daily)
            {
                if (fromDate.TimeOfDay == TimeSpan.Zero)
                    fromDate = fromDate.Date.AddHours(9).AddMinutes(15);

                if (toDate.TimeOfDay == TimeSpan.Zero || toDate.TimeOfDay > new TimeSpan(15, 30, 0))
                    toDate = toDate.Date.AddHours(15).AddMinutes(30);
            }

            if (fromDate >= toDate)
            {
                _logger.LogDebug("No new data to fetch for {TF}", timeFrame);
                return;
            }

            // Fetch from Angel One
            var candles = await _historicalService.FetchCandlesAsync(
                symbolId, angelOneToken, exchange, timeFrame, fromDate, toDate);

            if (!candles.Any())
            {
                _logger.LogDebug("No candles returned for {TF} from {From} to {To}", timeFrame, fromDate, toDate);
                return;
            }

            // Store in database in batches of 500
            var batchSize = 500;
            for (int i = 0; i < candles.Count; i += batchSize)
            {
                var batch = candles.Skip(i).Take(batchSize);
                await _unitOfWork.CandleRepository.AddCandlesAsync(batch);
                await _unitOfWork.SaveChangesAsync();
            }

            _logger.LogInformation("Stored {Count} {TF} candles for symbol {SymbolId}",
                candles.Count, timeFrame, symbolId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error backfilling {TF} for symbol {SymbolId}", timeFrame, symbolId);
        }
    }
}
