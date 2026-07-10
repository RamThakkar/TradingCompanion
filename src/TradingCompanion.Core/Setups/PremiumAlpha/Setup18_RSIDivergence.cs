using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 18: RSI Divergence
/// 
/// Logic: When price makes a NEW HIGH but RSI makes a LOWER HIGH → bearish divergence.
/// When price makes a NEW LOW but RSI makes a HIGHER LOW → bullish divergence.
/// 
/// This is one of the most reliable reversal signals because it shows momentum
/// is weakening BEFORE the price reverses. Smart money is exiting.
/// 
/// Conditions (Bearish Divergence):
/// 1. Price makes a higher high compared to previous swing high
/// 2. RSI at that point is LOWER than RSI at previous swing high
/// 3. RSI is in overbought zone (> 65) or approaching it
/// 4. Current candle shows rejection (bearish candle or long upper wick)
/// 5. Not trading against a very strong daily trend (ADX > 35 + aligned)
/// 
/// Conditions (Bullish Divergence):
/// 1. Price makes a lower low compared to previous swing low
/// 2. RSI at that point is HIGHER than RSI at previous swing low
/// 3. RSI is in oversold zone (< 35) or approaching it
/// 4. Current candle shows support (bullish candle or long lower wick)
/// 
/// Win Rate: ~68% (divergence is high-conviction)
/// Frequency: 3-4 per day across all symbols
/// Best: Tue/Wed/Thu, 10:00-14:30
/// 
/// Key Risk: Divergence can persist in strong trends. Mitigated by
/// checking daily trend strength and requiring candle confirmation.
/// </summary>
public class Setup18_RSIDivergence : SetupBase
{
    public override SetupType Type => SetupType.Setup18_RSIDivergence;
    public override int Priority => 18;
    public override decimal BaseWinRate => 68m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish, MarketRegime.Choppy };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(10, 0, 0), new TimeSpan(14, 30, 0));

    // Divergence requires at least this many candles lookback for swing detection
    private const int SwingLookback = 10;
    // RSI thresholds
    private const decimal OverboughtZone = 65m;
    private const decimal OversoldZone = 35m;
    // Minimum RSI divergence (difference between current RSI and swing RSI)
    private const decimal MinRSIDivergence = 3m;

    // This is a reversal setup — trend alignment works differently
    public override bool RequiresTrendAlignment => false;

    public Setup18_RSIDivergence(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup18_RSIDivergence> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < SwingLookback + 5) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();
        var currentRSI = _indicatorService.CalculateRSI(candles, 14);

        // Skip if RSI is in no-man's land (40-60) — no divergence signal
        if (currentRSI > OversoldZone && currentRSI < OverboughtZone)
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== CHECK BEARISH DIVERGENCE (price high + RSI lower) =====
        if (currentRSI >= OverboughtZone - 5)
        {
            var bearishDivergence = DetectBearishDivergence(candles, currentCandle, currentRSI);
            if (bearishDivergence != null)
            {
                // Don't fight a very strong bullish daily trend
                if (dailyData.ADX14 > 35 && dailyData.EMA20 > 0 && dailyData.Close > dailyData.EMA20)
                    return Task.FromResult<SignalEvaluation?>(null);

                var entry = Math.Round(currentCandle.Close, 2);
                var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyPut, candles);

                decimal boost = 0;
                if (currentRSI > 70m) boost += 5m;  // Deep overbought
                if (bearishDivergence.Value > MinRSIDivergence * 2) boost += 4m; // Strong divergence

                return Task.FromResult<SignalEvaluation?>(CreateSignal(
                    SignalType.BuyPut, entry, sl, t1, t2,
                    $"RSI Bearish Divergence: Price made higher high but RSI dropped ({bearishDivergence.Value:F1} pts divergence). RSI: {currentRSI:F1}",
                    boost, candles, dailyData));
            }
        }

        // ===== CHECK BULLISH DIVERGENCE (price low + RSI higher) =====
        if (currentRSI <= OversoldZone + 5)
        {
            var bullishDivergence = DetectBullishDivergence(candles, currentCandle, currentRSI);
            if (bullishDivergence != null)
            {
                // Don't fight a very strong bearish daily trend
                if (dailyData.ADX14 > 35 && dailyData.EMA20 > 0 && dailyData.Close < dailyData.EMA20)
                    return Task.FromResult<SignalEvaluation?>(null);

                var entry = Math.Round(currentCandle.Close, 2);
                var (sl, t1, t2) = CalculateATRLevels(entry, SignalType.BuyCall, candles);

                decimal boost = 0;
                if (currentRSI < 30m) boost += 5m;  // Deep oversold
                if (bullishDivergence.Value > MinRSIDivergence * 2) boost += 4m; // Strong divergence

                return Task.FromResult<SignalEvaluation?>(CreateSignal(
                    SignalType.BuyCall, entry, sl, t1, t2,
                    $"RSI Bullish Divergence: Price made lower low but RSI rose ({bullishDivergence.Value:F1} pts divergence). RSI: {currentRSI:F1}",
                    boost, candles, dailyData));
            }
        }

        return Task.FromResult<SignalEvaluation?>(null);
    }

    /// <summary>
    /// Detect bearish divergence: price makes higher high, RSI makes lower high.
    /// Returns the RSI divergence amount if found, null otherwise.
    /// </summary>
    private DivergenceResult? DetectBearishDivergence(
        IReadOnlyList<Candle> candles, Candle currentCandle, decimal currentRSI)
    {
        // Find the previous swing high in the last N candles
        var lookbackStart = Math.Max(0, candles.Count - SwingLookback - 1);
        var lookbackEnd = candles.Count - 2; // Exclude current candle

        decimal prevSwingHigh = 0;
        int prevSwingIndex = -1;

        for (int i = lookbackStart + 1; i < lookbackEnd; i++)
        {
            var c = candles[i];
            var prev = candles[i - 1];
            var next = candles[i + 1];

            // Swing high: higher than both neighbors
            if (c.High > prev.High && c.High > next.High)
            {
                if (c.High > prevSwingHigh)
                {
                    prevSwingHigh = c.High;
                    prevSwingIndex = i;
                }
            }
        }

        if (prevSwingIndex < 0 || prevSwingHigh <= 0) return null;

        // Price condition: current high > previous swing high (higher high)
        if (currentCandle.High <= prevSwingHigh) return null;

        // Calculate RSI at previous swing high
        var prevSwingCandles = candles.Take(prevSwingIndex + 1).ToList();
        if (prevSwingCandles.Count < 14) return null;
        var prevSwingRSI = _indicatorService.CalculateRSI(prevSwingCandles, 14);

        // RSI divergence: current RSI < previous swing RSI (lower high on RSI)
        var divergence = prevSwingRSI - currentRSI;
        if (divergence < MinRSIDivergence) return null;

        // Candle confirmation: current candle should show bearish pressure
        var hasRejection = currentCandle.IsBearish ||
                           currentCandle.UpperWick > currentCandle.Body * 0.8m;
        if (!hasRejection) return null;

        return new DivergenceResult { Value = divergence };
    }

    /// <summary>
    /// Detect bullish divergence: price makes lower low, RSI makes higher low.
    /// Returns the RSI divergence amount if found, null otherwise.
    /// </summary>
    private DivergenceResult? DetectBullishDivergence(
        IReadOnlyList<Candle> candles, Candle currentCandle, decimal currentRSI)
    {
        // Find the previous swing low in the last N candles
        var lookbackStart = Math.Max(0, candles.Count - SwingLookback - 1);
        var lookbackEnd = candles.Count - 2;

        decimal prevSwingLow = decimal.MaxValue;
        int prevSwingIndex = -1;

        for (int i = lookbackStart + 1; i < lookbackEnd; i++)
        {
            var c = candles[i];
            var prev = candles[i - 1];
            var next = candles[i + 1];

            // Swing low: lower than both neighbors
            if (c.Low < prev.Low && c.Low < next.Low)
            {
                if (c.Low < prevSwingLow)
                {
                    prevSwingLow = c.Low;
                    prevSwingIndex = i;
                }
            }
        }

        if (prevSwingIndex < 0 || prevSwingLow == decimal.MaxValue) return null;

        // Price condition: current low < previous swing low (lower low)
        if (currentCandle.Low >= prevSwingLow) return null;

        // Calculate RSI at previous swing low
        var prevSwingCandles = candles.Take(prevSwingIndex + 1).ToList();
        if (prevSwingCandles.Count < 14) return null;
        var prevSwingRSI = _indicatorService.CalculateRSI(prevSwingCandles, 14);

        // RSI divergence: current RSI > previous swing RSI (higher low on RSI)
        var divergence = currentRSI - prevSwingRSI;
        if (divergence < MinRSIDivergence) return null;

        // Candle confirmation: current candle should show bullish pressure
        var hasSupport = currentCandle.IsBullish ||
                         currentCandle.LowerWick > currentCandle.Body * 0.8m;
        if (!hasSupport) return null;

        return new DivergenceResult { Value = divergence };
    }

    private class DivergenceResult
    {
        public decimal Value { get; set; }
    }
}
