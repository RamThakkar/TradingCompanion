using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Technical indicator calculations
/// </summary>
public class TechnicalIndicatorService : ITechnicalIndicatorService
{
    private readonly ILogger<TechnicalIndicatorService> _logger;

    public TechnicalIndicatorService(ILogger<TechnicalIndicatorService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Calculate Exponential Moving Average
    /// </summary>
    public decimal CalculateEMA(IEnumerable<Candle> candles, int period)
    {
        var candleList = candles.ToList();
        if (candleList.Count < period)
            return candleList.LastOrDefault()?.Close ?? 0;

        var multiplier = 2.0m / (period + 1);
        var ema = candleList.Take(period).Average(c => c.Close);

        for (int i = period; i < candleList.Count; i++)
        {
            ema = (candleList[i].Close - ema) * multiplier + ema;
        }

        return Math.Round(ema, 2);
    }

    /// <summary>
    /// Calculate Average True Range (ATR)
    /// </summary>
    public decimal CalculateATR(IEnumerable<Candle> candles, int period)
    {
        var candleList = candles.ToList();
        if (candleList.Count < period + 1)
            return candleList.LastOrDefault()?.Range ?? 20;

        var trs = new List<decimal>();
        for (int i = 1; i < candleList.Count; i++)
        {
            var high = candleList[i].High;
            var low = candleList[i].Low;
            var prevClose = candleList[i - 1].Close;

            var tr = Math.Max(high - low,
                Math.Max(Math.Abs(high - prevClose), Math.Abs(low - prevClose)));
            trs.Add(tr);
        }

        return Math.Round(trs.TakeLast(period).Average(), 2);
    }

    /// <summary>
    /// Calculate Average Directional Index (ADX)
    /// </summary>
    public decimal CalculateADX(IEnumerable<Candle> candles, int period)
    {
        var candleList = candles.ToList();
        if (candleList.Count < period + 1) return 25;

        var plusDM = new List<decimal>();
        var minusDM = new List<decimal>();
        var tr = new List<decimal>();

        for (int i = 1; i < candleList.Count; i++)
        {
            var high = candleList[i].High;
            var low = candleList[i].Low;
            var prevHigh = candleList[i - 1].High;
            var prevLow = candleList[i - 1].Low;
            var prevClose = candleList[i - 1].Close;

            var plus = Math.Max(0, high - prevHigh);
            var minus = Math.Max(0, prevLow - low);
            var trueRange = Math.Max(high - low,
                Math.Max(Math.Abs(high - prevClose), Math.Abs(low - prevClose)));

            plusDM.Add(plus);
            minusDM.Add(minus);
            tr.Add(trueRange);
        }

        if (!tr.Any()) return 25;

        var avgTR = tr.TakeLast(period).Average();
        if (avgTR == 0) return 25;

        var avgPlusDM = plusDM.TakeLast(period).Average();
        var avgMinusDM = minusDM.TakeLast(period).Average();

        var plusDI = avgPlusDM / avgTR * 100;
        var minusDI = avgMinusDM / avgTR * 100;
        var dx = Math.Abs(plusDI - minusDI) / (plusDI + minusDI) * 100;

        return Math.Round(dx, 2);
    }

    /// <summary>
    /// Calculate Relative Strength Index (RSI)
    /// </summary>
    public decimal CalculateRSI(IEnumerable<Candle> candles, int period)
    {
        var candleList = candles.ToList();
        if (candleList.Count < period + 1) return 50;

        var gains = new List<decimal>();
        var losses = new List<decimal>();

        for (int i = 1; i < candleList.Count; i++)
        {
            var change = candleList[i].Close - candleList[i - 1].Close;
            if (change >= 0)
            {
                gains.Add(change);
                losses.Add(0);
            }
            else
            {
                gains.Add(0);
                losses.Add(Math.Abs(change));
            }
        }

        var avgGain = gains.TakeLast(period).Average();
        var avgLoss = losses.TakeLast(period).Average();

        if (avgLoss == 0) return 100;
        if (avgGain == 0) return 0;

        var rs = avgGain / avgLoss;
        var rsi = 100 - (100 / (1 + rs));

        return Math.Round(rsi, 2);
    }

    /// <summary>
    /// Calculate VWAP (Volume Weighted Average Price)
    /// </summary>
    public decimal CalculateVWAP(IEnumerable<Candle> candles)
    {
        var candleList = candles.ToList();
        if (!candleList.Any()) return 0;

        var totalValue = candleList.Sum(c => c.Close * c.Volume);
        var totalVolume = candleList.Sum(c => c.Volume);

        if (totalVolume == 0) return candleList.Last().Close;

        return Math.Round(totalValue / totalVolume, 2);
    }

    /// <summary>
    /// Get Previous Day High
    /// </summary>
    public decimal GetPreviousDayHigh(IEnumerable<DailyData> dailyData)
    {
        var last = dailyData.LastOrDefault();
        return last?.PDH ?? 0;
    }

    /// <summary>
    /// Get Previous Day Low
    /// </summary>
    public decimal GetPreviousDayLow(IEnumerable<DailyData> dailyData)
    {
        var last = dailyData.LastOrDefault();
        return last?.PDL ?? 0;
    }

    /// <summary>
    /// Get Previous Day Open
    /// </summary>
    public decimal GetPreviousDayOpen(IEnumerable<DailyData> dailyData)
    {
        var last = dailyData.LastOrDefault();
        return last?.PDO ?? 0;
    }

    /// <summary>
    /// Get Previous Day Close
    /// </summary>
    public decimal GetPreviousDayClose(IEnumerable<DailyData> dailyData)
    {
        var last = dailyData.LastOrDefault();
        return last?.PDC ?? 0;
    }

    /// <summary>
    /// Check if price is in a bullish trend
    /// </summary>
    public bool IsBullishTrend(decimal price, decimal ema)
        => price > ema;

    /// <summary>
    /// Check if price is in a bearish trend
    /// </summary>
    public bool IsBearishTrend(decimal price, decimal ema)
        => price < ema;

    /// <summary>
    /// Check if market is in a squeeze (hugging EMA)
    /// </summary>
    public bool IsSqueeze(decimal price, decimal ema, decimal threshold = 0.003m)
    {
        if (ema == 0) return false;
        var distance = Math.Abs(price - ema) / ema;
        return distance < threshold;
    }

    /// <summary>
    /// Check if RSI is overbought
    /// </summary>
    public bool IsOverbought(decimal rsi, decimal threshold = 70)
        => rsi > threshold;

    /// <summary>
    /// Check if RSI is oversold
    /// </summary>
    public bool IsOversold(decimal rsi, decimal threshold = 30)
        => rsi < threshold;
}