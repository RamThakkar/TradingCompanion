using Microsoft.Extensions.Logging;
using System.Text.Json;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Infrastructure.External.AngelOne;

/// <summary>
/// Fetches historical candle data from Angel One SmartAPI.
/// 
/// API: POST /rest/secure/angelbroking/historical/v1/getCandleData
/// Body: { exchange, symboltoken, interval, fromdate, todate }
/// Intervals: ONE_MINUTE, FIVE_MINUTE, FIFTEEN_MINUTE, ONE_DAY
/// Date format: "yyyy-MM-dd HH:mm"
/// 
/// Limits per request:
///   ONE_MINUTE / FIVE_MINUTE: max 30 days
///   FIFTEEN_MINUTE: max 200 days
///   ONE_DAY: max 2000 days
/// Rate limit: 3 requests/second
/// </summary>
public class AngelOneHistoricalService
{
    private const string HistoricalEndpoint = "/rest/secure/angelbroking/historical/v1/getCandleData";

    private readonly AngelOneAuthService _authService;
    private readonly ILogger<AngelOneHistoricalService> _logger;

    private DateTime _lastRequestTime = DateTime.MinValue;
    private readonly SemaphoreSlim _rateLimiter = new(1, 1);

    public AngelOneHistoricalService(
        AngelOneAuthService authService,
        ILogger<AngelOneHistoricalService> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    /// <summary>
    /// Fetch historical candles in chunks. Processes each chunk via the onChunkReceived callback
    /// so the caller can store/deduplicate immediately without accumulating in memory.
    /// </summary>
    /// <param name="symbolId">Database symbol ID to assign to each candle.</param>
    /// <param name="angelOneToken">Angel One instrument token (e.g. "99926000" for NIFTY).</param>
    /// <param name="exchange">Exchange code (e.g. "NSE").</param>
    /// <param name="timeFrame">Target timeframe.</param>
    /// <param name="fromDate">Start of date range.</param>
    /// <param name="toDate">End of date range.</param>
    /// <param name="onChunkReceived">Callback invoked for each chunk of candles. The caller stores and deduplicates.</param>
    /// <param name="cancellationToken">Cancellation token for graceful shutdown.</param>
    /// <returns>Total number of candles fetched across all chunks.</returns>
    public async Task<int> FetchCandlesInChunksAsync(
        long symbolId,
        string angelOneToken,
        string exchange,
        TimeFrame timeFrame,
        DateTime fromDate,
        DateTime toDate,
        Func<List<Candle>, Task> onChunkReceived,
        CancellationToken cancellationToken = default)
    {
        var interval = GetIntervalString(timeFrame);
        var maxDays = GetMaxDaysPerRequest(timeFrame);
        var totalFetched = 0;
        var chunkIndex = 0;

        _logger.LogInformation(
            "Starting chunked fetch: {Interval} for token {Token}, range {From:yyyy-MM-dd} to {To:yyyy-MM-dd}, chunk size {MaxDays} days",
            interval, angelOneToken, fromDate, toDate, maxDays);

        var currentFrom = fromDate;

        while (currentFrom < toDate && !cancellationToken.IsCancellationRequested)
        {
            var currentTo = currentFrom.AddDays(maxDays);
            if (currentTo > toDate) currentTo = toDate;

            chunkIndex++;
            var chunk = await FetchSingleChunkAsync(
                symbolId, angelOneToken, exchange, interval, timeFrame, currentFrom, currentTo);

            if (chunk.Count > 0)
            {
                await onChunkReceived(chunk);
                totalFetched += chunk.Count;
            }

            // Progress log every 10 chunks
            if (chunkIndex % 10 == 0)
            {
                _logger.LogInformation(
                    "Backfill progress: {Interval} token {Token} | chunk {Chunk} | total candles {Total} | at {Date:yyyy-MM-dd}",
                    interval, angelOneToken, chunkIndex, totalFetched, currentFrom);
            }

            currentFrom = currentTo;
        }

        _logger.LogInformation(
            "Chunked fetch complete: {Interval} token {Token} | {Chunks} chunks | {Total} candles",
            interval, angelOneToken, chunkIndex, totalFetched);

        return totalFetched;
    }

    private async Task<List<Candle>> FetchSingleChunkAsync(
        long symbolId,
        string symbolToken,
        string exchange,
        string interval,
        TimeFrame timeFrame,
        DateTime fromDate,
        DateTime toDate)
    {
        var candles = new List<Candle>();

        try
        {
            await EnforceRateLimitAsync();

            if (!_authService.IsAuthenticated())
            {
                await _authService.RefreshAuthenticationAsync();
            }

            using var client = _authService.CreateAuthenticatedClient();

            var payload = new
            {
                exchange,
                symboltoken = symbolToken,
                interval,
                fromdate = fromDate.ToString("yyyy-MM-dd HH:mm"),
                todate = toDate.ToString("yyyy-MM-dd HH:mm")
            };

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

            var response = await client.PostAsync(HistoricalEndpoint, content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Historical API error: {Status} for token {Token} [{From:yyyy-MM-dd} to {To:yyyy-MM-dd}]. Response: {Body}",
                    (int)response.StatusCode, symbolToken, fromDate, toDate,
                    responseBody.Length > 200 ? responseBody[..200] : responseBody);
                return candles;
            }

            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return candles; // No data for this range (non-trading days)
            }

            // Response format: [[timestamp, open, high, low, close, volume], ...]
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Array) continue;
                var arr = item.EnumerateArray().ToList();
                if (arr.Count < 6) continue;

                var timestampStr = arr[0].GetString();
                if (string.IsNullOrEmpty(timestampStr) || !DateTime.TryParse(timestampStr, out var timestamp))
                    continue;

                candles.Add(new Candle
                {
                    SymbolId = symbolId,
                    TimeFrame = timeFrame,
                    Timestamp = timestamp,
                    Open = arr[1].GetDecimal(),
                    High = arr[2].GetDecimal(),
                    Low = arr[3].GetDecimal(),
                    Close = arr[4].GetDecimal(),
                    Volume = arr[5].GetDecimal(),
                    CreatedAt = DateTime.UtcNow
                });
            }
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Network error fetching chunk for token {Token} [{From:yyyy-MM-dd} to {To:yyyy-MM-dd}]. Will retry on next run.",
                symbolToken, fromDate, toDate);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error fetching chunk for token {Token} [{From:yyyy-MM-dd} to {To:yyyy-MM-dd}]",
                symbolToken, fromDate, toDate);
        }

        return candles;
    }

    /// <summary>
    /// Enforce 3 requests/second rate limit.
    /// </summary>
    private async Task EnforceRateLimitAsync()
    {
        await _rateLimiter.WaitAsync();
        try
        {
            var elapsed = DateTime.UtcNow - _lastRequestTime;
            if (elapsed.TotalMilliseconds < 350)
            {
                await Task.Delay(350 - (int)elapsed.TotalMilliseconds);
            }
            _lastRequestTime = DateTime.UtcNow;
        }
        finally
        {
            _rateLimiter.Release();
        }
    }

    private static string GetIntervalString(TimeFrame tf) => tf switch
    {
        TimeFrame.OneMinute => "ONE_MINUTE",
        TimeFrame.FiveMinute => "FIVE_MINUTE",
        TimeFrame.FifteenMinute => "FIFTEEN_MINUTE",
        TimeFrame.Daily => "ONE_DAY",
        _ => "FIFTEEN_MINUTE"
    };

    private static int GetMaxDaysPerRequest(TimeFrame tf) => tf switch
    {
        TimeFrame.OneMinute => 30,
        TimeFrame.FiveMinute => 30,
        TimeFrame.FifteenMinute => 200,
        TimeFrame.Daily => 2000,
        _ => 30
    };
}
