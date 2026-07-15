using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Stage 6 — Swing Point Detector for Trailing SL.
/// 
/// A confirmed swing HIGH = a candle whose High is higher than both
/// the previous candle's High AND the next candle's High.
/// (i.e., the candle at index i is confirmed when candle i+1 closes lower-high)
///
/// A confirmed swing LOW = a candle whose Low is lower than both
/// the previous candle's Low AND the next candle's Low.
///
/// Used by TradeMonitorJob to trail the runner's SL after T1 is booked.
/// For LONG trades: trail SL up to latest confirmed swing LOW.
/// For SHORT trades: trail SL down to latest confirmed swing HIGH.
/// </summary>
public static class SwingPointDetector
{
    /// <summary>
    /// Find the latest confirmed swing LOW from recent 5-min candles.
    /// Returns null if no confirmed swing low exists in the lookback.
    /// 
    /// A swing low is confirmed when: candles[i].Low &lt; candles[i-1].Low AND candles[i].Low &lt; candles[i+1].Low
    /// We need at least 3 candles, and the most recent candle serves as confirmation.
    /// </summary>
    public static decimal? GetLatestSwingLow(IReadOnlyList<Candle> candles, int lookback = 10)
    {
        if (candles.Count < 3) return null;

        var startIdx = Math.Max(1, candles.Count - lookback);
        decimal? latestSwingLow = null;

        // Walk from oldest to newest within lookback (skip last candle — it's the confirmer)
        for (int i = candles.Count - 2; i >= startIdx; i--)
        {
            var prev = candles[i - 1];
            var curr = candles[i];
            var next = candles[i + 1];

            if (curr.Low < prev.Low && curr.Low < next.Low)
            {
                // This is a confirmed swing low — take the most recent one
                latestSwingLow = curr.Low;
                break; // Most recent confirmed swing (iterating backward)
            }
        }

        return latestSwingLow;
    }

    /// <summary>
    /// Find the latest confirmed swing HIGH from recent 5-min candles.
    /// Returns null if no confirmed swing high exists in the lookback.
    /// 
    /// A swing high is confirmed when: candles[i].High &gt; candles[i-1].High AND candles[i].High &gt; candles[i+1].High
    /// </summary>
    public static decimal? GetLatestSwingHigh(IReadOnlyList<Candle> candles, int lookback = 10)
    {
        if (candles.Count < 3) return null;

        var startIdx = Math.Max(1, candles.Count - lookback);
        decimal? latestSwingHigh = null;

        for (int i = candles.Count - 2; i >= startIdx; i--)
        {
            var prev = candles[i - 1];
            var curr = candles[i];
            var next = candles[i + 1];

            if (curr.High > prev.High && curr.High > next.High)
            {
                latestSwingHigh = curr.High;
                break;
            }
        }

        return latestSwingHigh;
    }

    /// <summary>
    /// Get ALL confirmed swing lows within the lookback period, ordered newest first.
    /// Useful for finding the best trailing SL candidate above entry.
    /// </summary>
    public static List<decimal> GetSwingLows(IReadOnlyList<Candle> candles, int lookback = 20)
    {
        var swings = new List<decimal>();
        if (candles.Count < 3) return swings;

        var startIdx = Math.Max(1, candles.Count - lookback);

        for (int i = candles.Count - 2; i >= startIdx; i--)
        {
            var prev = candles[i - 1];
            var curr = candles[i];
            var next = candles[i + 1];

            if (curr.Low < prev.Low && curr.Low < next.Low)
            {
                swings.Add(curr.Low);
            }
        }

        return swings; // Already newest-first (iterated backward)
    }

    /// <summary>
    /// Get ALL confirmed swing highs within the lookback period, ordered newest first.
    /// </summary>
    public static List<decimal> GetSwingHighs(IReadOnlyList<Candle> candles, int lookback = 20)
    {
        var swings = new List<decimal>();
        if (candles.Count < 3) return swings;

        var startIdx = Math.Max(1, candles.Count - lookback);

        for (int i = candles.Count - 2; i >= startIdx; i--)
        {
            var prev = candles[i - 1];
            var curr = candles[i];
            var next = candles[i + 1];

            if (curr.High > prev.High && curr.High > next.High)
            {
                swings.Add(curr.High);
            }
        }

        return swings;
    }
}
