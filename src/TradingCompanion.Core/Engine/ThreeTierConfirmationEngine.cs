using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// DEPRECATED — 3-Tier Confirmation Engine (old fakeout filter).
/// Replaced by SpecSignalEngine's built-in confirmation candle logic.
/// Kept registered in DI to avoid runtime errors but never called.
/// </summary>
[Obsolete("Replaced by SpecSignalEngine confirmation logic. Dead code.")]
public class ThreeTierConfirmationEngine
{
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<ThreeTierConfirmationEngine> _logger;

    // Store pending signals for confirmation
    private readonly Dictionary<string, PendingSignal> _pendingSignals = new();

    public ThreeTierConfirmationEngine(
        ITechnicalIndicatorService indicatorService,
        ILogger<ThreeTierConfirmationEngine> logger)
    {
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Process a potential signal through the 3-Tier Engine
    /// </summary>
    public async Task<SignalConfirmationResult> ProcessSignalAsync(
        string symbolCode,
        SignalEvaluation potentialSignal,
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context)
    {
        var result = new SignalConfirmationResult
        {
            IsConfirmed = false,
            Status = "Pending",
            Signal = potentialSignal
        };

        // ===== TIER 1: Breakout Detection =====
        // This is already done by the setup evaluation

        // Check if we already have a pending signal for this symbol
        if (_pendingSignals.TryGetValue(symbolCode, out var pending))
        {
            // ===== TIER 2: Decision Zone (Next 2 candles) =====
            var currentCandle = candles.Last();
            var candlesSinceSignal = candles.Count - pending.SignalCandleIndex;

            // If 3 candles have passed without confirmation, timeout
            if (candlesSinceSignal > 3)
            {
                _pendingSignals.Remove(symbolCode);
                result.Status = "Timeout - Cancelled";
                result.Reason = "No confirmation within 3 candles.";
                return result;
            }

            // Check if price has reversed back into the breakout level
            if (pending.SignalType == SignalType.BuyCall)
            {
                if (currentCandle.Close < pending.BreakoutLevel)
                {
                    _pendingSignals.Remove(symbolCode);
                    result.Status = "Fakeout Detected";
                    result.Reason = $"Price reversed back below breakout level {pending.BreakoutLevel}";
                    result.IsConfirmed = false;
                    return result;
                }

                // Check for continuation (confirmation)
                if (candlesSinceSignal >= 2 &&
                    currentCandle.Close > pending.BreakoutLevel + 10 &&
                    IsStrongCandle(currentCandle))
                {
                    // ===== TIER 3: Final Confirmation =====
                    var finalCheck = await FinalConfirmationAsync(candles, dailyData, context, potentialSignal);
                    if (finalCheck.IsConfirmed)
                    {
                        _pendingSignals.Remove(symbolCode);
                        result.Status = "Confirmed";
                        result.Reason = "Breakout confirmed with strong candle + indicator alignment.";
                        result.IsConfirmed = true;
                        result.ConfidenceBoost = finalCheck.ConfidenceBoost;
                    }
                }
            }
            else if (pending.SignalType == SignalType.BuyPut)
            {
                if (currentCandle.Close > pending.BreakoutLevel)
                {
                    _pendingSignals.Remove(symbolCode);
                    result.Status = "Fakeout Detected";
                    result.Reason = $"Price reversed back above breakout level {pending.BreakoutLevel}";
                    result.IsConfirmed = false;
                    return result;
                }

                if (candlesSinceSignal >= 2 &&
                    currentCandle.Close < pending.BreakoutLevel - 10 &&
                    IsStrongCandle(currentCandle))
                {
                    var finalCheck = await FinalConfirmationAsync(candles, dailyData, context, potentialSignal);
                    if (finalCheck.IsConfirmed)
                    {
                        _pendingSignals.Remove(symbolCode);
                        result.Status = "Confirmed";
                        result.Reason = "Breakdown confirmed with strong candle + indicator alignment.";
                        result.IsConfirmed = true;
                        result.ConfidenceBoost = finalCheck.ConfidenceBoost;
                    }
                }
            }

            return result;
        }

        // ===== TIER 1: New Potential Signal =====
        // Add to pending signals for confirmation
        var currentCandle2 = candles.Last();
        var candleIndex = candles.Count - 1;

        var pendingSignal = new PendingSignal
        {
            Symbol = symbolCode,
            SignalType = potentialSignal.SignalType,
            BreakoutLevel = potentialSignal.EntryPrice,
            SignalCandleIndex = candleIndex,
            Timestamp = DateTime.UtcNow
        };

        _pendingSignals[symbolCode] = pendingSignal;
        result.Status = "Tier 1 - Pending Confirmation";
        result.Reason = "Breakout detected. Awaiting confirmation candle.";

        _logger.LogDebug("Pending signal added for {Symbol}: {SignalType} at {EntryPrice}",
            symbolCode, potentialSignal.SignalType, potentialSignal.EntryPrice);

        return result;
    }

    private async Task<FinalConfirmationResult> FinalConfirmationAsync(
        IReadOnlyList<Candle> candles,
        DailyData dailyData,
        MarketContext context,
        SignalEvaluation signal)
    {
        var result = new FinalConfirmationResult { IsConfirmed = false };

        var currentCandle = candles.Last();
        var ema = _indicatorService.CalculateEMA(candles, 20);
        var atr = _indicatorService.CalculateATR(candles, 14);
        var rsi = _indicatorService.CalculateRSI(candles, 14);
        var adx = _indicatorService.CalculateADX(candles, 14);

        int conditionsMet = 0;

        // 1. Strong Candle
        if (IsStrongCandle(currentCandle))
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }

        // 2. ADX confirms trend (> 25)
        if (adx > 25)
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }

        // 3. RSI confirms direction
        if (signal.SignalType == SignalType.BuyCall && rsi > 50 && rsi < 70)
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }
        else if (signal.SignalType == SignalType.BuyPut && rsi < 50 && rsi > 30)
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }

        // 4. Price vs EMA (trend alignment)
        if (signal.SignalType == SignalType.BuyCall && currentCandle.Close > ema)
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }
        else if (signal.SignalType == SignalType.BuyPut && currentCandle.Close < ema)
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }

        // 5. ATR expansion (volatility)
        var avgATR = candles.TakeLast(10).Average(c => c.Range);
        if (atr > avgATR * 1.2m)
        {
            conditionsMet++;
            result.ConfidenceBoost += 5;
        }

        // At least 3 conditions must be met
        if (conditionsMet >= 3)
        {
            result.IsConfirmed = true;
            result.ConfidenceBoost = Math.Min(30, result.ConfidenceBoost);
        }

        await Task.CompletedTask;
        return result;
    }

    private bool IsStrongCandle(Candle candle)
    {
        return candle.BodyRatio > 0.6m && candle.WickRatio < 0.4m;
    }

    public void ClearPendingSignals()
    {
        _pendingSignals.Clear();
    }

    private class PendingSignal
    {
        public string Symbol { get; set; } = string.Empty;
        public SignalType SignalType { get; set; }
        public decimal BreakoutLevel { get; set; }
        public int SignalCandleIndex { get; set; }
        public DateTime Timestamp { get; set; }
    }

    private class FinalConfirmationResult
    {
        public bool IsConfirmed { get; set; }
        public int ConfidenceBoost { get; set; }
    }
}

public class SignalConfirmationResult
{
    public bool IsConfirmed { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public int ConfidenceBoost { get; set; }
    public SignalEvaluation? Signal { get; set; }
}