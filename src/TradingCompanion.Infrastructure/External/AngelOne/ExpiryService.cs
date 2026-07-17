using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace TradingCompanion.Infrastructure.External.AngelOne;

/// <summary>
/// Fetches real expiry dates and lot sizes from Angel One's instrument master.
/// 
/// Source: https://margincalculator.angelbroking.com/OpenAPI_File/files/OpenAPIScripMaster.json
/// This file is updated daily by Angel One and contains ALL instruments with:
/// - token, symbol, name, expiry (dd-MM-yyyy), lotsize, instrumenttype, exch_seg
///
/// Usage:
/// - On startup (or daily via Hangfire), fetch the instrument master
/// - Parse FUTIDX entries for NIFTY, BANKNIFTY, SENSEX
/// - Extract nearest expiry date → that's the current week/month expiry
/// - Extract lot size → always up-to-date, no hardcoding needed
///
/// This handles holidays automatically:
/// - If Tuesday is a holiday, NIFTY expiry moves to Monday
/// - The instrument master already reflects the correct shifted date
/// - We just read what Angel One tells us — no static assumptions
/// </summary>
public class ExpiryService
{
    private const string InstrumentMasterUrl =
        "https://margincalculator.angelbroking.com/OpenAPI_File/files/OpenAPIScripMaster.json";

    private readonly ILogger<ExpiryService> _logger;
    private readonly HttpClient _httpClient;

    // Cached expiry data (refreshed daily)
    private Dictionary<string, ExpiryInfo> _expiryCache = new();
    private DateTime _lastFetchDate = DateTime.MinValue;

    public ExpiryService(ILogger<ExpiryService> logger)
    {
        _logger = logger;
        // Force HTTP/1.1 — Angel One's server drops HTTP/2 connections on large files
        var handler = new HttpClientHandler();
        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(300), // 5 min for 33MB file
            DefaultRequestVersion = new Version(1, 1)
        };
    }

    /// <summary>
    /// Get the current/nearest expiry date for a symbol.
    /// Returns null if data not available (fetch hasn't run yet).
    /// </summary>
    public ExpiryInfo? GetExpiryInfo(string symbolCode)
    {
        var key = symbolCode.ToUpper();
        return _expiryCache.TryGetValue(key, out var info) ? info : null;
    }

    /// <summary>
    /// Check if today is an expiry day for the given symbol.
    /// Uses REAL expiry dates from Angel One — handles holidays automatically.
    /// </summary>
    public bool IsExpiryDay(string symbolCode)
    {
        var info = GetExpiryInfo(symbolCode);
        if (info == null) return false; // Data not available, assume not expiry

        var today = DateTime.Now.Date; // IST
        return info.NearestWeeklyExpiry == today || info.NearestMonthlyExpiry == today;
    }

    /// <summary>
    /// Check if today is a monthly expiry for the given symbol.
    /// </summary>
    public bool IsMonthlyExpiry(string symbolCode)
    {
        var info = GetExpiryInfo(symbolCode);
        if (info == null) return false;

        var today = DateTime.Now.Date;
        return info.NearestMonthlyExpiry == today;
    }

    /// <summary>
    /// Get the current lot size for a symbol (from instrument master).
    /// Returns 0 if not available.
    /// </summary>
    public int GetLotSize(string symbolCode)
    {
        var info = GetExpiryInfo(symbolCode);
        return info?.LotSize ?? 0;
    }

    /// <summary>
    /// Get futures tokens for all symbols — used for WebSocket subscription to get volume data.
    /// Returns dictionary: symbolCode → (token, exchange) for NFO/BFO futures contracts.
    /// </summary>
    public Dictionary<string, (string token, string exchange)> GetFuturesTokens()
    {
        var result = new Dictionary<string, (string, string)>();
        foreach (var (sym, info) in _expiryCache)
        {
            if (!string.IsNullOrEmpty(info.FuturesToken))
            {
                result[sym] = (info.FuturesToken, info.FuturesExchange);
            }
        }
        return result;
    }

    /// <summary>
    /// Fetch and parse the Angel One instrument master file.
    /// Call this daily (before market open) via Hangfire job.
    /// 
    /// The file is ~50MB JSON array with all NSE/BSE instruments.
    /// We only extract FUTIDX entries for our 3 symbols.
    /// </summary>
    public async Task RefreshExpiryDataAsync()
    {
        try
        {
            _logger.LogInformation("Fetching Angel One instrument master for expiry dates...");

            var response = await _httpClient.GetAsync(InstrumentMasterUrl);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Failed to fetch instrument master: HTTP {Status}", (int)response.StatusCode);
                return;
            }

            var stream = await response.Content.ReadAsStreamAsync();

            // Parse the large JSON array (streaming to avoid OOM)
            var instruments = await JsonSerializer.DeserializeAsync<List<InstrumentEntry>>(stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (instruments == null || instruments.Count == 0)
            {
                _logger.LogWarning("Instrument master returned empty data");
                return;
            }

            _logger.LogInformation("Instrument master loaded: {Count} instruments", instruments.Count);

            // Extract expiry info for our symbols
            var today = DateTime.Now.Date;
            var newCache = new Dictionary<string, ExpiryInfo>();

            foreach (var symbolCode in new[] { "NIFTY", "BANKNIFTY", "SENSEX" })
            {
                var exch = symbolCode == "SENSEX" ? "BFO" : "NFO";

                // Find all FUTIDX entries for this symbol (futures show expiry clearly)
                var futures = instruments
                    .Where(i => i.Name?.ToUpper() == symbolCode
                             && i.InstrumentType == "FUTIDX"
                             && i.ExchSeg == exch
                             && !string.IsNullOrEmpty(i.Expiry))
                    .ToList();

                if (!futures.Any())
                {
                    // Fallback: try OPTIDX entries
                    futures = instruments
                        .Where(i => i.Name?.ToUpper() == symbolCode
                                 && (i.InstrumentType == "OPTIDX" || i.InstrumentType == "FUTIDX")
                                 && !string.IsNullOrEmpty(i.Expiry))
                        .Take(100)
                        .ToList();
                }

                if (!futures.Any())
                {
                    _logger.LogWarning("No futures/options found for {Symbol} in instrument master", symbolCode);
                    continue;
                }

                // Parse expiry dates and find nearest
                var expiryDates = futures
                    .Select(f => ParseExpiryDate(f.Expiry))
                    .Where(d => d.HasValue && d.Value >= today)
                    .Select(d => d!.Value)
                    .Distinct()
                    .OrderBy(d => d)
                    .ToList();

                if (!expiryDates.Any())
                {
                    _logger.LogWarning("No upcoming expiry dates found for {Symbol}", symbolCode);
                    continue;
                }

                // Get lot size from the nearest future
                var nearestFuture = futures
                    .Where(f => ParseExpiryDate(f.Expiry) >= today)
                    .OrderBy(f => ParseExpiryDate(f.Expiry))
                    .FirstOrDefault();

                var lotSize = 0;
                if (nearestFuture != null && int.TryParse(nearestFuture.LotSize, out var ls))
                    lotSize = ls;

                // Nearest weekly = first upcoming expiry
                // Nearest monthly = last expiry of current or next month
                var nearestWeekly = expiryDates.First();
                var nearestMonthly = expiryDates
                    .Where(d => d == expiryDates.Where(e => e.Month == d.Month).Max())
                    .OrderBy(d => d)
                    .FirstOrDefault();

                newCache[symbolCode] = new ExpiryInfo
                {
                    Symbol = symbolCode,
                    NearestWeeklyExpiry = nearestWeekly,
                    NearestMonthlyExpiry = nearestMonthly,
                    AllUpcomingExpiries = expiryDates.Take(10).ToList(),
                    LotSize = lotSize,
                    FuturesToken = nearestFuture?.Token ?? "",
                    FuturesExchange = exch,
                    LastUpdated = DateTime.Now
                };

                _logger.LogInformation(
                    "Expiry for {Symbol}: Next={Next:dd-MMM}, Monthly={Monthly:dd-MMM}, LotSize={Lot}, FutToken={Token}",
                    symbolCode, nearestWeekly, nearestMonthly, lotSize, nearestFuture?.Token ?? "N/A");
            }

            // Atomic swap
            _expiryCache = newCache;
            _lastFetchDate = today;

            _logger.LogInformation("Expiry data refreshed successfully for {Count} symbols", newCache.Count);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Network error fetching instrument master. Using cached data.");
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse instrument master JSON");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error refreshing expiry data");
        }
    }

    /// <summary>
    /// Parse Angel One expiry date format: "28JUL2022" or "28-07-2022"
    /// </summary>
    private static DateTime? ParseExpiryDate(string? expiryStr)
    {
        if (string.IsNullOrEmpty(expiryStr)) return null;

        // Try format: "28-07-2022"
        if (DateTime.TryParseExact(expiryStr, "dd-MM-yyyy",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d1))
            return d1;

        // Try format: "28JUL2022"
        if (DateTime.TryParseExact(expiryStr, "ddMMMyyyy",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d2))
            return d2;

        // Try format: "28-Jul-2022"
        if (DateTime.TryParse(expiryStr, out var d3))
            return d3;

        return null;
    }
}

/// <summary>
/// Expiry information for a symbol — fetched from Angel One instrument master.
/// </summary>
public class ExpiryInfo
{
    public string Symbol { get; set; } = string.Empty;
    public DateTime NearestWeeklyExpiry { get; set; }
    public DateTime NearestMonthlyExpiry { get; set; }
    public List<DateTime> AllUpcomingExpiries { get; set; } = new();
    public int LotSize { get; set; }
    public DateTime LastUpdated { get; set; }

    /// <summary>Angel One token for the nearest-month FUTURES contract (for volume data)</summary>
    public string FuturesToken { get; set; } = string.Empty;

    /// <summary>Exchange segment for futures (NFO for NIFTY/BANKNIFTY, BFO for SENSEX)</summary>
    public string FuturesExchange { get; set; } = string.Empty;
}

/// <summary>
/// Single instrument entry from Angel One's OpenAPIScripMaster.json
/// </summary>
internal class InstrumentEntry
{
    public string? Token { get; set; }
    public string? Symbol { get; set; }
    public string? Name { get; set; }
    public string? Expiry { get; set; }
    public string? Strike { get; set; }
    public string? LotSize { get; set; }
    public string? InstrumentType { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("exch_seg")]
    public string? ExchSeg { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("tick_size")]
    public string? TickSize { get; set; }
}
