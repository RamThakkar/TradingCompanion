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
/// Intervals: ONE_MINUTE, FIVE_MINUTE, FIFTEEN_MINUTE, THIRTY_MINUTE, ONE_HOUR, ONE_DAY
/// Date format: "yyyy-MM-dd HH:mm"
/// 
/// Limits:
/// - ONE_MINUTE: max 30 days per request
/// - FIVE_MINUTE: max 30 days per request
/// - FIFTEEN_MINUTE: max 200 days per request
/// - ONE_DAY: max 2000 days per request (~5.5 years)
/// - Rate limit: 3 requests per second
/// </summary>
public class AngelOneHistoricalService
{
    private const string HistoricalEndpoint = "/rest/secure/angelbroking/historical/v1/getCandleData";

    private readonly AngelOneAuthService _authService;
    private readonly ILogger<AngelOneHistoricalService> _logger;

    // Rate limiting: max 3 requests/second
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
    /// Fetch historical candle data for a symbol.
    /// Automatically chunks large date ranges into API-allowed sizes.
    /// </summary>
    public async Task<List<Candle>> FetchCandlesAsync(
        long symbolId,
        string angelOneToken,
        string exchange,
        TimeFrame timeFrame,
        DateTime fromDate,
        DateTime toDate)
    {
        var allCandles = new List<Candle>();
        var interval = GetIntervalString(timeFrame);
        var maxDaysPerRequest = GetMaxDaysPerRequest(timeFrame);

        _logger.LogInformation(
            "Fetching {Interval} candles for token {Token} from {From:yyyy-MM-dd} to {To:yyyy-MM-dd}",
            interval, angelOneToken, fromDate, toDate);

        // Chunk into API-allowed date ranges
        var currentFrom = fromDate;
        var requestCount = 0;

        while (currentFrom < toDate)
        {
            var currentTo = currentFrom.AddDays(maxDaysPerRequest);
            if (currentTo > toDate) currentTo = toDate;

            var candles = await FetchChunkAsync(
                symbolId, angelOneToken, exchange, interval, timeFrame, currentFrom, currentTo);

            if (candles.Any())
            {
                allCandles.AddRange(candles);
            }

            requestCount++;
            if (requestCount % 50 == 0)
            {
                _logger.LogInformation("Progress: {Count} candles fetched, at date {Date:yyyy-MM-dd}",
                    allCandles.Count, currentFrom);
            }

            currentFrom = currentTo;
        }

        _logger.LogInformation(
            "Completed: {Count} candles fetched for token {Token} ({Interval})",
            allCandles.Count, angelOneToken, interval);

        return allCandles;
    }

    /// <summary>
    /// Fetch a single chunk of candle data (within API limits).
    /// </summary>
    private async Task<List<Candle>> FetchChunkAsync(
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
            await RateLimitAsync();

            if (!_authService.IsAuthenticated())
            {
                await _authService.RefreshAuthenticationAsync();
            }

            using var client = _authService.CreateAuthenticatedClient();

            var payload = new
            {
                exchange = exchange,
                symboltoken = symbolToken,
                interval = interval,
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
                    "Historical API returned {Status} for {Token} {From:yyyy-MM-dd} to {To:yyyy-MM-dd}: {Body}",
                    response.StatusCode, symbolToken, fromDate, toDate,
                    responseBody.Length > 200 ? responseBody.Substring(0, 200) : responseBody);
                return candles;
            }

            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                // No data for this range - normal for non-trading days/hours
                return candles;
            }

            // Each data element is: [timestamp, open, high, low, close, volume]
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Array) continue;

                var arr = item.EnumerateArray().ToList();
                if (arr.Count < 6) continue;

                var timestampStr = arr[0].GetString();
                if (string.IsNullOrEmpty(timestampStr)) continue;

                if (!DateTime.TryParse(timestampStr, out var timestamp)) continue;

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
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Error fetching chunk for {Token} from {From:yyyy-MM-dd} to {To:yyyy-MM-dd}",
                symbolToken, fromDate, toDate);
        }

        return candles;
    }

    /// <summary>
    /// Rate limiting: wait if we're calling too fast (max 3/sec).
    /// </summary>
    private async Task RateLimitAsync()
    {
        await _rateLimiter.WaitAsync();
        try
        {
            var elapsed = DateTime.UtcNow - _lastRequestTime;
            if (elapsed.TotalMilliseconds < 350) // ~3 requests per second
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
