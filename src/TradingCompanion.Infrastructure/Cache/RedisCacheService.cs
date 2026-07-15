using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.Cache;

public class RedisCacheService : IRedisCacheService
{
    private readonly IDistributedCache _cache;
    private readonly ILogger<RedisCacheService> _logger;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly TimeSpan _defaultExpiry = TimeSpan.FromHours(24);

    public RedisCacheService(
        IDistributedCache cache,
        ILogger<RedisCacheService> logger)
    {
        _cache = cache;
        _logger = logger;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };
    }

    private string GetKey(string symbolCode, string suffix)
        => $"trading:{symbolCode}:{suffix}";

    // ===== CANDLES =====
    public async Task<IReadOnlyList<Candle>> GetCandlesAsync(string symbolCode, TimeFrame timeframe)
    {
        var key = GetKey(symbolCode, $"candles:{timeframe}");
        var data = await GetAsync<List<Candle>>(key);
        return data ?? new List<Candle>();
    }

    public async Task SetCandlesAsync(string symbolCode, TimeFrame timeframe, IReadOnlyList<Candle> candles)
    {
        var key = GetKey(symbolCode, $"candles:{timeframe}");
        await SetAsync(key, candles.ToList(), TimeSpan.FromMinutes(30));
    }

    // ===== DAILY DATA =====
    public async Task<DailyData?> GetDailyDataAsync(string symbolCode)
    {
        var key = GetKey(symbolCode, "daily");
        return await GetAsync<DailyData>(key);
    }

    public async Task SetDailyDataAsync(string symbolCode, DailyData dailyData)
    {
        var key = GetKey(symbolCode, "daily");
        await SetAsync(key, dailyData, TimeSpan.FromHours(12));
    }

    // ===== SIGNALS =====
    public async Task<IReadOnlyList<SignalEvaluation>> GetSignalsAsync(string symbolCode)
    {
        var key = GetKey(symbolCode, "signals");
        var data = await GetAsync<List<SignalEvaluation>>(key);
        return data ?? new List<SignalEvaluation>();
    }

    public async Task SetSignalsAsync(string symbolCode, IReadOnlyList<SignalEvaluation> signals)
    {
        var key = GetKey(symbolCode, "signals");
        await SetAsync(key, signals.ToList(), TimeSpan.FromMinutes(15));
    }

    // ===== MARKET CONTEXT =====
    public async Task<MarketContext?> GetMarketContextAsync(string symbolCode)
    {
        var key = GetKey(symbolCode, "context");
        return await GetAsync<MarketContext>(key);
    }

    public async Task SetMarketContextAsync(string symbolCode, MarketContext context)
    {
        var key = GetKey(symbolCode, "context");
        await SetAsync(key, context, TimeSpan.FromMinutes(5));
    }

    // ===== REGIME =====
    public async Task<MarketRegime?> GetRegimeAsync(string symbolCode)
    {
        var key = GetKey(symbolCode, "regime");
        return await GetAsync<MarketRegime>(key);
    }

    public async Task SetRegimeAsync(string symbolCode, MarketRegime regime)
    {
        var key = GetKey(symbolCode, "regime");
        await SetAsync(key, regime, TimeSpan.FromHours(24));
    }

    // ===== VIX =====
    public async Task<decimal?> GetVIXAsync()
    {
        var key = "trading:vix";
        return await GetAsync<decimal>(key);
    }

    public async Task SetVIXAsync(decimal vix)
    {
        var key = "trading:vix";
        await SetAsync(key, vix, TimeSpan.FromHours(18)); // Lasts from market open to next morning
    }

    // ===== ATR / ADX =====
    public async Task<decimal?> GetATRAsync(string symbolCode)
    {
        var key = GetKey(symbolCode, "atr");
        return await GetAsync<decimal>(key);
    }

    public async Task SetATRAsync(string symbolCode, decimal atr)
    {
        var key = GetKey(symbolCode, "atr");
        await SetAsync(key, atr, TimeSpan.FromMinutes(15));
    }

    public async Task<decimal?> GetADXAsync(string symbolCode)
    {
        var key = GetKey(symbolCode, "adx");
        return await GetAsync<decimal>(key);
    }

    public async Task SetADXAsync(string symbolCode, decimal adx)
    {
        var key = GetKey(symbolCode, "adx");
        await SetAsync(key, adx, TimeSpan.FromMinutes(15));
    }

    // ===== GENERIC =====
    public async Task<T?> GetAsync<T>(string key)
    {
        try
        {
            var data = await _cache.GetStringAsync(key);
            if (string.IsNullOrEmpty(data)) return default;
            return JsonSerializer.Deserialize<T>(data, _jsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis Get failed for key: {Key}", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? expiry = null)
    {
        try
        {
            var json = JsonSerializer.Serialize(value, _jsonOptions);
            var options = new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = expiry ?? _defaultExpiry
            };
            await _cache.SetStringAsync(key, json, options);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis Set failed for key: {Key}", key);
        }
    }

    public async Task RemoveAsync(string key)
    {
        try
        {
            await _cache.RemoveAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Redis Remove failed for key: {Key}", key);
        }
    }

    public async Task<bool> ExistsAsync(string key)
    {
        try
        {
            var data = await _cache.GetStringAsync(key);
            return !string.IsNullOrEmpty(data);
        }
        catch
        {
            return false;
        }
    }

    public async Task ClearSymbolCacheAsync(string symbolCode)
    {
        var keys = new[]
        {
            $"trading:{symbolCode}:candles:FifteenMinute",
            $"trading:{symbolCode}:daily",
            $"trading:{symbolCode}:signals",
            $"trading:{symbolCode}:context",
            $"trading:{symbolCode}:regime",
            $"trading:{symbolCode}:atr",
            $"trading:{symbolCode}:adx"
        };

        foreach (var key in keys)
        {
            await RemoveAsync(key);
        }
    }
}
