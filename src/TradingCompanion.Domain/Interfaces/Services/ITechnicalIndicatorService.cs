using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Calculates technical indicators
/// </summary>
public interface ITechnicalIndicatorService
{
    decimal CalculateEMA(IEnumerable<Candle> candles, int period);
    decimal CalculateATR(IEnumerable<Candle> candles, int period);
    decimal CalculateADX(IEnumerable<Candle> candles, int period);
    decimal CalculateRSI(IEnumerable<Candle> candles, int period);
    decimal CalculateVWAP(IEnumerable<Candle> candles);

    decimal GetPreviousDayHigh(IEnumerable<DailyData> dailyData);
    decimal GetPreviousDayLow(IEnumerable<DailyData> dailyData);
    decimal GetPreviousDayOpen(IEnumerable<DailyData> dailyData);
    decimal GetPreviousDayClose(IEnumerable<DailyData> dailyData);

    bool IsBullishTrend(decimal price, decimal ema);
    bool IsBearishTrend(decimal price, decimal ema);
    bool IsSqueeze(decimal price, decimal ema, decimal threshold = 0.003m);
    bool IsOverbought(decimal rsi, decimal threshold = 70);
    bool IsOversold(decimal rsi, decimal threshold = 30);
}