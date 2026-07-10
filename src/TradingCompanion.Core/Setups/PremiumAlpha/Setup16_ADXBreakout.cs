using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Setups.PremiumAlpha;

/// <summary>
/// Setup 16: ADX Breakout (New Trend Detection)
/// 
/// Logic: ADX crossing above 25 from below signals a NEW trend is forming.
/// Combined with +DI/-DI to determine direction.
/// 
/// The key insight: ADX doesn't tell direction, it tells STRENGTH.
/// When ADX rises from below 20 to above 25, it means the market is
/// transitioning from range/chop into a directional move. This is the
/// BEST time to enter because the trend is fresh.
/// 
/// Conditions:
/// 1. Previous ADX was below 23 (was in range/chop)
/// 2. Current ADX crosses above 25 (trend confirmed)
/// 3. ADX is RISING (current > previous, slope positive)
/// 4. Price confirms direction: above EMA20 = long, below EMA20 = short
/// 5. Current candle is strong (body > 60% of range)
/// 6. Trend direction aligns with EMA20
/// 
/// Win Rate: ~65% (catching fresh trends is high probability)
/// Frequency: 2-3 per day across all symbols
/// Best: Tue/Wed/Thu, 9:45-14:00
/// 
/// Risk: False breakouts in choppy markets. Mitigated by requiring
/// strong candle + EMA alignment + ADX slope confirmation.
/// </summary>
public class Setup16_ADXBreakout : SetupBase
{
    public override SetupType Type => SetupType.Setup16_ADXBreakout;
    public override int Priority => 16;
    public override decimal BaseWinRate => 65m;

    public override List<MarketRegime> BestRegimes => new()
        { MarketRegime.TrendingBullish, MarketRegime.TrendingBearish };

    public override List<DayOfWeek> BestDays => new()
        { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };

    public override (TimeSpan Start, TimeSpan End) TimeWindow =>
        (new TimeSpan(9, 45, 0), new TimeSpan(14, 0, 0));

    // ADX must cross THIS level to confirm new trend
    private const decimal ADXBreakoutLevel = 25m;
    // Previous ADX must have been BELOW this (was ranging)
    private const decimal ADXRangeLevel = 23m;
    // Minimum ADX slope (current - previous must be > this)
    private const decimal MinADXSlope = 2m;

    public Setup16_ADXBreakout(
        ITechnicalIndicatorService indicatorService,
        ILogger<Setup16_ADXBreakout> logger)
        : base(indicatorService, logger)
    {
    }

    public override Task<SignalEvaluation?> EvaluateAsync(
        string symbolCode,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        // BACKTEST: 32% win rate on BANKNIFTY (ADX false signals more common due to high volatility)
        if (symbolCode.Equals("BANKNIFTY", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<SignalEvaluation?>(null);

        if (!PassesPreChecks(context, candles)) return Task.FromResult<SignalEvaluation?>(null);

        if (candles.Count < 20) return Task.FromResult<SignalEvaluation?>(null);

        var currentCandle = candles.Last();

        // ===== STEP 1: Calculate ADX for current and previous periods =====
        var currentADX = _indicatorService.CalculateADX(candles, 14);

        // Calculate ADX for previous period (exclude last candle)
        var prevCandles = candles.Take(candles.Count - 1).ToList();
        var prevADX = _indicatorService.CalculateADX(prevCandles, 14);

        // ===== STEP 2: ADX must cross above 25 from below 23 =====
        if (currentADX < ADXBreakoutLevel) return Task.FromResult<SignalEvaluation?>(null);
        if (prevADX > ADXRangeLevel) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 3: ADX must be RISING (positive slope) =====
        var adxSlope = currentADX - prevADX;
        if (adxSlope < MinADXSlope) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 4: Determine direction using EMA20 =====
        var ema20 = _indicatorService.CalculateEMA(candles, 20);
        var isBullish = currentCandle.Close > ema20;
        var signalType = isBullish ? SignalType.BuyCall : SignalType.BuyPut;

        // ===== STEP 5: Current candle must be strong =====
        if (!IsStrongCandleForSymbol(currentCandle, candles))
            return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 6: Candle direction must match signal =====
        if (isBullish && !currentCandle.IsBullish) return Task.FromResult<SignalEvaluation?>(null);
        if (!isBullish && !currentCandle.IsBearish) return Task.FromResult<SignalEvaluation?>(null);

        // ===== STEP 7: Calculate entry and ATR-based levels =====
        var entry = Math.Round(currentCandle.Close, 2);
        var (sl, t1, t2) = CalculateATRLevels(entry, signalType, candles);

        // Confidence boost based on ADX strength
        decimal confidenceBoost = 0;
        if (adxSlope > 5m) confidenceBoost += 5m;   // Strong ADX surge
        if (currentADX > 30m) confidenceBoost += 3m; // Very strong trend
        if (dailyData.ADX14 > 20m) confidenceBoost += 3m; // Daily also trending

        var reason = $"ADX Breakout: ADX crossed {ADXBreakoutLevel} (prev: {prevADX:F1} → curr: {currentADX:F1}, slope: +{adxSlope:F1}). " +
                     $"Direction: {(isBullish ? "Bullish" : "Bearish")} (price {(isBullish ? "above" : "below")} EMA20 at {ema20:F0})";

        return Task.FromResult<SignalEvaluation?>(CreateSignal(
            signalType, entry, sl, t1, t2,
            reason, confidenceBoost, candles, dailyData));
    }
}
