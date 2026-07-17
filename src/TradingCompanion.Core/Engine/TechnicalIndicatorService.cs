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
    /// Calculate Average Directional Index (ADX) using Wilder's smoothing.
    /// Requires at least 2×period candles for accurate calculation.
    /// 
    /// Algorithm:
    /// 1. Calculate +DM, -DM, TR for each bar
    /// 2. Use Wilder's smoothing (not simple average) for ATR14, +DM14, -DM14
    /// 3. Calculate +DI and -DI from smoothed values
    /// 4. Calculate DX from DI values
    /// 5. Smooth DX using Wilder's method to get ADX
    /// </summary>
    public decimal CalculateADX(IEnumerable<Candle> candles, int period)
    {
        var candleList = candles.ToList();
        // Need at least 2×period+1 bars for proper ADX smoothing
        if (candleList.Count < period * 2 + 1) 
        {
            // Fallback: if we have enough for at least one DX, use simple approach
            if (candleList.Count < period + 1) return 0;
        }

        // Step 1: Calculate raw +DM, -DM, TR for each bar
        var plusDMRaw = new List<decimal>();
        var minusDMRaw = new List<decimal>();
        var trRaw = new List<decimal>();

        for (int i = 1; i < candleList.Count; i++)
        {
            var high = candleList[i].High;
            var low = candleList[i].Low;
            var prevHigh = candleList[i - 1].High;
            var prevLow = candleList[i - 1].Low;
            var prevClose = candleList[i - 1].Close;

            var upMove = high - prevHigh;
            var downMove = prevLow - low;

            // +DM: upMove if upMove > downMove AND upMove > 0, else 0
            var plus = (upMove > downMove && upMove > 0) ? upMove : 0;
            // -DM: downMove if downMove > upMove AND downMove > 0, else 0
            var minus = (downMove > upMove && downMove > 0) ? downMove : 0;

            var trueRange = Math.Max(high - low,
                Math.Max(Math.Abs(high - prevClose), Math.Abs(low - prevClose)));

            plusDMRaw.Add(plus);
            minusDMRaw.Add(minus);
            trRaw.Add(trueRange);
        }

        if (trRaw.Count < period) return 0;

        // Step 2: Wilder's smoothing for first period (seed = sum of first 'period' values)
        var smoothedTR = trRaw.Take(period).Sum();
        var smoothedPlusDM = plusDMRaw.Take(period).Sum();
        var smoothedMinusDM = minusDMRaw.Take(period).Sum();

        // Calculate DX series for ADX smoothing
        var dxValues = new List<decimal>();

        // First DX value at index (period-1)
        if (smoothedTR > 0)
        {
            var plusDI = (smoothedPlusDM / smoothedTR) * 100m;
            var minusDI = (smoothedMinusDM / smoothedTR) * 100m;
            var diSum = plusDI + minusDI;
            if (diSum > 0)
                dxValues.Add(Math.Abs(plusDI - minusDI) / diSum * 100m);
            else
                dxValues.Add(0);
        }
        else
        {
            dxValues.Add(0);
        }

        // Step 3: Continue Wilder's smoothing for remaining bars
        for (int i = period; i < trRaw.Count; i++)
        {
            // Wilder's smoothing: smoothed = prev_smoothed - (prev_smoothed / period) + current_value
            smoothedTR = smoothedTR - (smoothedTR / period) + trRaw[i];
            smoothedPlusDM = smoothedPlusDM - (smoothedPlusDM / period) + plusDMRaw[i];
            smoothedMinusDM = smoothedMinusDM - (smoothedMinusDM / period) + minusDMRaw[i];

            if (smoothedTR > 0)
            {
                var plusDI = (smoothedPlusDM / smoothedTR) * 100m;
                var minusDI = (smoothedMinusDM / smoothedTR) * 100m;
                var diSum = plusDI + minusDI;
                if (diSum > 0)
                    dxValues.Add(Math.Abs(plusDI - minusDI) / diSum * 100m);
                else
                    dxValues.Add(0);
            }
            else
            {
                dxValues.Add(0);
            }
        }

        // Step 4: Smooth DX to get ADX (Wilder's smoothing on DX values)
        if (dxValues.Count < period) 
        {
            // Not enough DX values for full ADX smoothing, return last DX
            return Math.Round(dxValues.Last(), 2);
        }

        // ADX seed = average of first 'period' DX values
        var adx = dxValues.Take(period).Average();

        // Continue Wilder's smoothing for remaining DX values
        for (int i = period; i < dxValues.Count; i++)
        {
            adx = ((adx * (period - 1)) + dxValues[i]) / period;
        }

        return Math.Round(adx, 2);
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

        var totalVolume = candleList.Sum(c => c.Volume);
        if (totalVolume == 0) return candleList.Last().Close;

        var totalValue = candleList.Sum(c => c.Close * c.Volume);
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

    // ===== FIBONACCI =====

    /// <summary>
    /// Calculate Fibonacci retracement levels from Previous Day High/Low.
    /// 
    /// For a BULLISH day (close > open): levels are measured from Low upward.
    ///   A pullback to 61.8% means price retraced 61.8% of yesterday's range → strong support.
    /// 
    /// For a BEARISH day (close < open): levels are measured from High downward.
    ///   A rally to 61.8% means price retraced 61.8% of yesterday's range → strong resistance.
    /// </summary>
    public FibonacciLevels CalculateFibonacciLevels(decimal high, decimal low, bool isBullishDay)
    {
        var range = high - low;

        if (isBullishDay)
        {
            // Bullish: retracement from top (price pulling back down from high)
            return new FibonacciLevels
            {
                High = high,
                Low = low,
                Range = range,
                IsBullish = true,
                Level236 = high - (range * 0.236m),
                Level382 = high - (range * 0.382m),
                Level500 = high - (range * 0.500m),
                Level618 = high - (range * 0.618m),  // Golden ratio — strongest support
                Level786 = high - (range * 0.786m)
            };
        }
        else
        {
            // Bearish: retracement from bottom (price bouncing up from low)
            return new FibonacciLevels
            {
                High = high,
                Low = low,
                Range = range,
                IsBullish = false,
                Level236 = low + (range * 0.236m),
                Level382 = low + (range * 0.382m),
                Level500 = low + (range * 0.500m),
                Level618 = low + (range * 0.618m),  // Golden ratio — strongest resistance
                Level786 = low + (range * 0.786m)
            };
        }
    }

    /// <summary>
    /// Check if a price is near any Fibonacci level.
    /// Returns "61.8%" / "50%" / "38.2%" etc., or "None" if not near any level.
    /// Tolerance: default 0.3% of price (e.g., within ~72pts for Nifty at 24000).
    /// </summary>
    public string GetNearestFibLevel(decimal price, FibonacciLevels levels, decimal tolerancePercent = 0.003m)
    {
        if (price <= 0 || levels.Range <= 0) return "None";

        var tolerance = price * tolerancePercent;

        // Check in order of importance (Golden ratio first)
        if (Math.Abs(price - levels.Level618) <= tolerance) return "61.8%";
        if (Math.Abs(price - levels.Level500) <= tolerance) return "50%";
        if (Math.Abs(price - levels.Level382) <= tolerance) return "38.2%";
        if (Math.Abs(price - levels.Level786) <= tolerance) return "78.6%";
        if (Math.Abs(price - levels.Level236) <= tolerance) return "23.6%";

        return "None";
    }
}