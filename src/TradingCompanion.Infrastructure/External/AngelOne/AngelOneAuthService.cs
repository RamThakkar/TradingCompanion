using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OtpNet;
using System.Text.Json;

namespace TradingCompanion.Infrastructure.External.AngelOne;

public class AngelOneAuthService
{
    private readonly string _totpSecret;
    private readonly string _apiKey;
    private readonly string _clientCode;
    private readonly string _clientPin;
    private readonly ILogger<AngelOneAuthService> _logger;
    private string? _feedToken;
    private string? _jwtToken;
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
    /// Authenticate with Angel One and get FeedToken
    /// </summary>
    public async Task<bool> AuthenticateAsync()
    {
        try
        {
            var totp = GenerateTOTP();
            _logger.LogInformation($"🔐 Logging in with TOTP: {totp}");

            // Step 1: Login to get JWT token
            var loginResult = await LoginAsync(totp);
            if (string.IsNullOrEmpty(loginResult))
            {
                _logger.LogError("Login failed - no JWT token received");
                return false;
            }
            _jwtToken = loginResult;

            // Step 2: Get FeedToken using the JWT session
            _feedToken = await GetFeedTokenAsync();
            if (string.IsNullOrEmpty(_feedToken))
            {
                _logger.LogError("Failed to get FeedToken");
                return false;
            }

            _tokenExpiry = DateTime.UtcNow.AddHours(24);
            _logger.LogInformation($"✅ Authenticated successfully. FeedToken: {_feedToken.Substring(0, 10)}...");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Authentication failed");
            return false;
        }
    }

    private async Task<string> LoginAsync(string totp)
    {
        using var httpClient = new HttpClient();
        httpClient.DefaultRequestHeaders.Add("X-ClientCode", _clientCode);
        httpClient.DefaultRequestHeaders.Add("X-APIKey", _apiKey);

        var loginPayload = new
        {
            clientCode = _clientCode,
            password = _clientPin,
            totp = totp
        };

        var json = JsonSerializer.Serialize(loginPayload);
        var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        // ✅ ADD LOGGING
        _logger.LogInformation($"📤 Login Request: ClientCode={_clientCode}, TOTP={totp}");
        _logger.LogInformation($"📤 Request Body: {json}");

        var response = await httpClient.PostAsync("https://apiconnect.angelbroking.com/rest/secure/angelbroking/user/v1/loginByPassword",content);

        var responseContent = await response.Content.ReadAsStringAsync();
        _logger.LogInformation($"📥 Response Status: {response.StatusCode}");
        _logger.LogInformation($"📥 Response Body: {responseContent}");

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError($"Login failed: {responseContent}");
            return string.Empty;
        }

        using var document = JsonDocument.Parse(responseContent);
        var jwtToken = document.RootElement
            .GetProperty("data")
            .GetProperty("jwtToken")
            .GetString();

        return jwtToken ?? string.Empty;
    }

    private async Task<string> GetFeedTokenAsync()
    {
        // ✅ The FeedToken is generated AFTER login session is established
        // It's returned as part of the login response or via a separate call

        using var httpClient = new HttpClient();
        httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_jwtToken}");
        httpClient.DefaultRequestHeaders.Add("X-APIKey", _apiKey);
        httpClient.DefaultRequestHeaders.Add("X-ClientCode", _clientCode);

        var response = await httpClient.GetAsync(
            "https://apiconnect.angelbroking.com/rest/secure/angelbroking/user/v1/getFeedToken");

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            _logger.LogError($"GetFeedToken failed: {error}");
            return string.Empty;
        }

        var jsonResponse = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(jsonResponse);
        var feedToken = document.RootElement
            .GetProperty("data")
            .GetProperty("feedToken")
            .GetString();

        return feedToken ?? string.Empty;
    }

    public string GenerateTOTP()
    {
        if (string.IsNullOrEmpty(_totpSecret))
        {
            _logger.LogError("TOTP Secret is not configured!");
            return string.Empty;
        }

        try
        {
            var secretBytes = Base32Encoding.ToBytes(_totpSecret);
            var totp = new Totp(secretBytes, step: 30, totpSize: 6);
            var code = totp.ComputeTotp(DateTime.UtcNow);
            return code;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate TOTP");
            return string.Empty;
        }
    }

    public bool IsAuthenticated()
    {
        return !string.IsNullOrEmpty(_feedToken) && DateTime.UtcNow < _tokenExpiry;
    }

    public string GetFeedToken()
    {
        if (!IsAuthenticated())
        {
            throw new InvalidOperationException("Not authenticated. Call AuthenticateAsync() first.");
        }
        return _feedToken!;
    }

    public string GetJwtToken()
    {
        if (!IsAuthenticated())
        {
            throw new InvalidOperationException("Not authenticated. Call AuthenticateAsync() first.");
        }
        return _jwtToken!;
    }

    public async Task RefreshAuthenticationAsync()
    {
        await AuthenticateAsync();
    }

    /// <summary>
    /// Get remaining seconds until current TOTP expires
    /// </summary>
    public int GetRemainingSeconds()
    {
        var now = DateTime.UtcNow;
        var secondsSinceEpoch = (int)(now - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        return 30 - (secondsSinceEpoch % 30);
    }
}
