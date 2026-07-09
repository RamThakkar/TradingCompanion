using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Services;

public interface IRedisCacheService
{
    // ===== CANDLES =====
    Task<IReadOnlyList<Candle>> GetCandlesAsync(string symbolCode, TimeFrame timeframe);
    Task SetCandlesAsync(string symbolCode, TimeFrame timeframe, IReadOnlyList<Candle> candles);

    // ===== DAILY DATA =====
    Task<DailyData?> GetDailyDataAsync(string symbolCode);
    Task SetDailyDataAsync(string symbolCode, DailyData dailyData);

    // ===== SIGNALS =====
    Task<IReadOnlyList<SignalEvaluation>> GetSignalsAsync(string symbolCode);
    Task SetSignalsAsync(string symbolCode, IReadOnlyList<SignalEvaluation> signals);

    // ===== MARKET CONTEXT =====
    Task<MarketContext?> GetMarketContextAsync(string symbolCode);
    Task SetMarketContextAsync(string symbolCode, MarketContext context);

    // ===== REGIME =====
    Task<MarketRegime?> GetRegimeAsync(string symbolCode);
    Task SetRegimeAsync(string symbolCode, MarketRegime regime);

    // ===== VIX =====
    Task<decimal?> GetVIXAsync();
    Task SetVIXAsync(decimal vix);

    // ===== ATR / ADX =====
    Task<decimal?> GetATRAsync(string symbolCode);
    Task SetATRAsync(string symbolCode, decimal atr);
    Task<decimal?> GetADXAsync(string symbolCode);
    Task SetADXAsync(string symbolCode, decimal adx);

    // ===== GENERIC =====
    Task<T?> GetAsync<T>(string key);
    Task SetAsync<T>(string key, T value, TimeSpan? expiry = null);
    Task RemoveAsync(string key);
    Task<bool> ExistsAsync(string key);
    Task ClearSymbolCacheAsync(string symbolCode);
}
