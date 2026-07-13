using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Interfaces.Services;
using TradingCompanion.Infrastructure.External.AngelOne;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Fetches live India VIX via Angel One REST API every minute during market hours.
/// 
/// WHY THIS EXISTS:
/// The WebSocket service also fetches VIX every 60s, but ONLY while processing ticks.
/// If the WebSocket disconnects or no ticks arrive (pre-market, post-market), VIX goes stale.
/// This job runs independently via Hangfire, ensuring VIX always refreshes during market hours.
/// 
/// Schedule: Every minute, Mon-Fri, 9:15 AM - 3:30 PM IST (3:45 - 10:00 UTC)
/// Token: 99926017 (INDIA VIX on NSE)
/// Cache TTL: 5 minutes (short — ensures staleness is caught quickly)
/// </summary>
public class VIXLiveRefreshJob
{
    private const string VIX_TOKEN = "99926017";
    private const string VIX_SYMBOL = "INDIA VIX";

    private readonly AngelOneAuthService _authService;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VIXLiveRefreshJob> _logger;

    public VIXLiveRefreshJob(
        AngelOneAuthService authService,
        IServiceScopeFactory scopeFactory,
        ILogger<VIXLiveRefreshJob> logger)
    {
        _authService = authService;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [global::Hangfire.AutomaticRetry(Attempts = 1)]
    public async Task ExecuteAsync()
    {
        try
        {
            // Check if market is open (IST: 9:15 AM - 3:30 PM, Mon-Fri)
            var istNow = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.UtcNow,
                TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"));

            if (istNow.DayOfWeek == DayOfWeek.Saturday || istNow.DayOfWeek == DayOfWeek.Sunday)
                return;

            var timeOfDay = istNow.TimeOfDay;
            if (timeOfDay < new TimeSpan(9, 15, 0) || timeOfDay > new TimeSpan(15, 35, 0))
                return;

            if (!_authService.IsAuthenticated())
            {
                _logger.LogDebug("VIX refresh skipped: not authenticated");
                return;
            }

            using var client = _authService.CreateAuthenticatedClient();
            var payload = new
            {
                exchange = "NSE",
                tradingsymbol = VIX_SYMBOL,
                symboltoken = VIX_TOKEN
            };

            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await client.PostAsync("/rest/secure/angelbroking/order/v1/getLtpData", content);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("VIX refresh: API returned {Status}", response.StatusCode);
                return;
            }

            var body = await response.Content.ReadAsStringAsync();
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("data", out var data))
            {
                var ltp = data.TryGetProperty("ltp", out var ltpProp) ? ltpProp.GetDecimal() : 0;
                if (ltp <= 0 && data.TryGetProperty("close", out var closeProp))
                    ltp = closeProp.GetDecimal();

                if (ltp > 0 && ltp < 100) // VIX sanity check (typically 8-50)
                {
                    using var scope = _scopeFactory.CreateScope();
                    var cacheService = scope.ServiceProvider.GetRequiredService<IRedisCacheService>();

                    // Use shorter TTL (5 min) so staleness is detected quickly
                    await cacheService.SetVIXAsync(ltp);
                    _logger.LogDebug("VIX refreshed via Hangfire job: {VIX:F2}", ltp);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "VIX live refresh failed (non-critical)");
        }
    }
}
