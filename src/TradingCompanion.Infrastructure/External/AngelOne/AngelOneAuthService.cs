using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OtpNet;
using System.Text.Json;

namespace TradingCompanion.Infrastructure.External.AngelOne;

/// <summary>
/// Handles Angel One SmartAPI authentication: TOTP generation, login, JWT + FeedToken retrieval.
/// 
/// API Reference (from Angel One SmartAPI docs):
/// - Login: POST /rest/auth/angelbroking/user/v1/loginByPassword
/// - Headers required: X-PrivateKey, X-UserType, X-SourceID, X-ClientLocalIP, X-ClientPublicIP, X-MACAddress
/// - Body: { clientcode, password, totp }
/// - Response: { data: { jwtToken, refreshToken, feedToken } }
/// </summary>
public class AngelOneAuthService
{
    private const string BaseUrl = "https://apiconnect.angelone.in";
    private const string LoginPath = "/rest/auth/angelbroking/user/v1/loginByPassword";

    private readonly string _totpSecret;
    private readonly string _apiKey;
    private readonly string _clientCode;
    private readonly string _clientPin;
    private readonly ILogger<AngelOneAuthService> _logger;

    private string? _feedToken;
    private string? _jwtToken;
    private string? _refreshToken;
    private DateTime _tokenExpiry;

    public AngelOneAuthService(
        IConfiguration configuration,
        ILogger<AngelOneAuthService> logger)
    {
        _totpSecret = configuration["AngelOne:TOTPSecret"] ?? string.Empty;
        _apiKey = configuration["AngelOne:APIKey"] ?? string.Empty;
        _clientCode = configuration["AngelOne:ClientCode"] ?? string.Empty;
        _clientPin = configuration["AngelOne:ClientPIN"] ?? string.Empty;
        _logger = logger;
    }

    /// <summary>
    /// Authenticate with Angel One SmartAPI. Gets JWT + FeedToken.
    /// </summary>
    public async Task<bool> AuthenticateAsync()
    {
        try
        {
            if (string.IsNullOrEmpty(_apiKey) || string.IsNullOrEmpty(_clientCode) ||
                string.IsNullOrEmpty(_clientPin) || string.IsNullOrEmpty(_totpSecret))
            {
                _logger.LogError("Angel One credentials not configured. Check appsettings.Development.json");
                return false;
            }

            var totp = GenerateTOTP();
            if (string.IsNullOrEmpty(totp))
            {
                _logger.LogError("Failed to generate TOTP");
                return false;
            }

            _logger.LogInformation("Authenticating with Angel One... (TOTP generated)");

            using var httpClient = new HttpClient();
            httpClient.Timeout = TimeSpan.FromSeconds(30); // Prevent indefinite blocking
            httpClient.DefaultRequestHeaders.Clear();

            // Required SmartAPI headers
            AddSmartApiHeaders(httpClient);

            var loginPayload = new
            {
                clientcode = _clientCode,
                password = _clientPin,
                totp = totp
            };

            var json = JsonSerializer.Serialize(loginPayload);
            var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

            var response = await httpClient.PostAsync($"{BaseUrl}{LoginPath}", content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Login failed. Status: {Status}, Body: {Body}",
                    response.StatusCode, responseBody);
                return false;
            }

            // Parse response
            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;

            if (!root.TryGetProperty("data", out var data))
            {
                _logger.LogError("Login response missing 'data' field. Response: {Body}", responseBody);
                return false;
            }

            _jwtToken = data.TryGetProperty("jwtToken", out var jwt) ? jwt.GetString() : null;
            _feedToken = data.TryGetProperty("feedToken", out var feed) ? feed.GetString() : null;
            _refreshToken = data.TryGetProperty("refreshToken", out var refresh) ? refresh.GetString() : null;

            if (string.IsNullOrEmpty(_jwtToken))
            {
                _logger.LogError("Login succeeded but no JWT token in response");
                return false;
            }

            if (string.IsNullOrEmpty(_feedToken))
            {
                _logger.LogWarning("Login succeeded but no FeedToken in response. WebSocket may not work.");
            }

            _tokenExpiry = DateTime.UtcNow.AddHours(24);

            _logger.LogInformation("Angel One authenticated. JWT: {Jwt}..., FeedToken: {Feed}",
                _jwtToken.Substring(0, Math.Min(20, _jwtToken.Length)),
                _feedToken?.Substring(0, Math.Min(10, _feedToken?.Length ?? 0)) ?? "N/A");

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Authentication failed with exception");
            return false;
        }
    }

    /// <summary>
    /// Generate TOTP code from the configured secret.
    /// </summary>
    public string GenerateTOTP()
    {
        if (string.IsNullOrEmpty(_totpSecret))
        {
            _logger.LogError("TOTP Secret is not configured");
            return string.Empty;
        }

        try
        {
            var secretBytes = Base32Encoding.ToBytes(_totpSecret);
            var totp = new Totp(secretBytes, step: 30, totpSize: 6);
            return totp.ComputeTotp(DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate TOTP");
            return string.Empty;
        }
    }

    public bool IsAuthenticated() =>
        !string.IsNullOrEmpty(_jwtToken) && DateTime.UtcNow < _tokenExpiry;

    public string GetFeedToken()
    {
        if (!IsAuthenticated() || string.IsNullOrEmpty(_feedToken))
        {
            _logger.LogWarning("GetFeedToken called but not authenticated or token missing");
            return string.Empty; // Return empty instead of throwing — callers handle gracefully
        }
        return _feedToken;
    }

    public string GetJwtToken()
    {
        if (!IsAuthenticated() || string.IsNullOrEmpty(_jwtToken))
        {
            _logger.LogWarning("GetJwtToken called but not authenticated");
            return string.Empty;
        }
        return _jwtToken;
    }

    public string GetClientCode() => _clientCode;
    public string GetApiKey() => _apiKey;

    public async Task RefreshAuthenticationAsync()
    {
        _logger.LogInformation("Refreshing Angel One authentication...");
        await AuthenticateAsync();
    }

    /// <summary>
    /// Create an HttpClient with all required SmartAPI headers pre-configured.
    /// Use this for making authenticated API calls (historical data, etc.)
    /// </summary>
    public HttpClient CreateAuthenticatedClient()
    {
        if (!IsAuthenticated())
            throw new InvalidOperationException("Not authenticated");

        var client = new HttpClient();
        client.BaseAddress = new Uri(BaseUrl);
        client.Timeout = TimeSpan.FromSeconds(30); // Prevent indefinite blocking on API calls
        AddSmartApiHeaders(client);
        client.DefaultRequestHeaders.Add("Authorization", $"Bearer {_jwtToken}");
        return client;
    }

    /// <summary>
    /// Add the required SmartAPI headers to an HttpClient.
    /// Angel One requires these on ALL requests.
    /// </summary>
    private void AddSmartApiHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.Add("Accept", "application/json");
        client.DefaultRequestHeaders.Add("X-UserType", "USER");
        client.DefaultRequestHeaders.Add("X-SourceID", "WEB");
        client.DefaultRequestHeaders.Add("X-ClientLocalIP", "127.0.0.1");
        client.DefaultRequestHeaders.Add("X-ClientPublicIP", "127.0.0.1");
        client.DefaultRequestHeaders.Add("X-MACAddress", "AA:BB:CC:DD:EE:FF");
        client.DefaultRequestHeaders.Add("X-PrivateKey", _apiKey);
    }

    /// <summary>
    /// Get remaining seconds until current TOTP expires
    /// </summary>
    public int GetRemainingSeconds()
    {
        var secondsSinceEpoch = (int)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        return 30 - (secondsSinceEpoch % 30);
    }
}
