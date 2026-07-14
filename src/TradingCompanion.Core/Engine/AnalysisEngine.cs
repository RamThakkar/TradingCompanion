using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Engine.MarketStructure;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;
using TradingCompanion.Domain.Models;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Generates comprehensive market analysis reports (Daily/Weekly/Monthly).
/// Uses ALL available indicators to produce zero-ambiguity, actionable analysis.
/// </summary>
public class AnalysisEngine
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly SupportResistanceEngine _srEngine;
    private readonly MultiTimeframeAnalyzer _mtfAnalyzer;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<AnalysisEngine> _logger;

    public AnalysisEngine(
        IUnitOfWork unitOfWork,
        ITechnicalIndicatorService indicatorService,
        SupportResistanceEngine srEngine,
        MultiTimeframeAnalyzer mtfAnalyzer,
        IRedisCacheService cacheService,
        ILogger<AnalysisEngine> logger)
    {
        _unitOfWork = unitOfWork;
        _indicatorService = indicatorService;
        _srEngine = srEngine;
        _mtfAnalyzer = mtfAnalyzer;
        _cacheService = cacheService;
        _logger = logger;
    }


    /// <summary>
    /// Generate DAILY analysis — live during market, actionable for today.
    /// </summary>
    public async Task<AnalysisReport> GenerateDailyAnalysisAsync(string symbol)
    {
        var today = DateTime.UtcNow.Date;
        var report = new AnalysisReport
        {
            Symbol = symbol,
            Period = "Daily",
            GeneratedAt = DateTime.UtcNow,
            PeriodStart = today,
            PeriodEnd = today
        };

        try
        {
            // Fetch data
            var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);
            var dailyCandles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol, TimeFrame.Daily, 50);
            var candles15m = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol, TimeFrame.FifteenMinute, 100);

            if (dailyData == null || dailyCandles.Count < 5)
            {
                report.Verdict.Summary = "Insufficient data for analysis";
                return report;
            }

            var currentPrice = candles15m.Count > 0 ? candles15m.Last().Close : dailyData.Close;

            // Calculate indicators
            report.Indicators = BuildIndicatorSnapshot(dailyData, dailyCandles, candles15m, currentPrice);

            // Populate VIX from Redis cache (live) or database (today only)
            try
            {
                decimal? vixValue = await _cacheService.GetVIXAsync();
                if (vixValue == null || vixValue <= 0)
                {
                    var latestVix = await _unitOfWork.VIXRepository.GetLatestAsync();
                    if (latestVix != null && latestVix.Date >= DateTime.UtcNow.Date)
                        vixValue = latestVix.Close;
                }
                if (vixValue != null && vixValue > 0)
                {
                    report.Indicators.VIX = new IndicatorValue
                    {
                        Name = "India VIX",
                        Value = vixValue.Value,
                        Signal = vixValue > 20 ? "high_fear" : vixValue > 15 ? "moderate" : "low_complacent",
                        Interpretation = vixValue > 20
                            ? $"{vixValue:F1} — HIGH FEAR (expect big moves, widen SL, reduce size)"
                            : vixValue > 15
                            ? $"{vixValue:F1} — MODERATE (normal volatility, standard rules apply)"
                            : $"{vixValue:F1} — LOW/COMPLACENT (expect range-bound, tight SL works)"
                    };
                }
            }
            catch { /* VIX not available — leave default */ }

            // Build trend structure
            report.Trend = BuildTrendStructure(dailyCandles, candles15m, currentPrice);

            // Calculate key levels
            report.Levels = BuildKeyLevels(dailyData, dailyCandles, candles15m, currentPrice);

            // Generate verdict
            report.Verdict = BuildVerdict(report.Indicators, report.Trend, report.Levels, currentPrice);

            // Detect today's candle pattern (from latest daily candle)
            var latestDailyCandle = dailyCandles.Last();
            var (dailyPattern, dailyType) = DetectCandlePattern(
                latestDailyCandle.Open, latestDailyCandle.High, latestDailyCandle.Low, latestDailyCandle.Close);
            report.Verdict.CandlePattern = dailyPattern;
            report.Verdict.CandleType = dailyType;

            // Build game plan
            report.Plan = BuildGamePlan(report.Verdict, report.Indicators, report.Levels, report.Trend, currentPrice);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating daily analysis for {Symbol}", symbol);
            report.Verdict.Summary = "Error generating analysis";
        }

        return report;
    }


    /// <summary>
    /// Generate WEEKLY analysis — comprehensive week review + next week playbook.
    /// </summary>
    public async Task<AnalysisReport> GenerateWeeklyAnalysisAsync(string symbol)
    {
        var today = DateTime.UtcNow.Date;
        var weekStart = today.AddDays(-(int)today.DayOfWeek + 1); // Monday
        var weekEnd = weekStart.AddDays(4); // Friday

        var report = new AnalysisReport
        {
            Symbol = symbol,
            Period = "Weekly",
            GeneratedAt = DateTime.UtcNow,
            PeriodStart = weekStart,
            PeriodEnd = weekEnd
        };

        try
        {
            var dailyCandles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol, TimeFrame.Daily, 50);
            var dailyDataRange = await _unitOfWork.DailyDataRepository.GetRangeAsync(symbol, weekStart, weekEnd);
            var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);
            var candles15m = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol, TimeFrame.FifteenMinute, 200);

            if (dailyCandles.Count < 5 || dailyData == null)
            {
                report.Verdict.Summary = "Insufficient data for weekly analysis";
                return report;
            }

            var currentPrice = dailyCandles.Last().Close;

            // Weekly candle from daily data
            var weekCandles = dailyCandles.Where(c => c.Timestamp.Date >= weekStart && c.Timestamp.Date <= weekEnd).ToList();
            var weekHigh = weekCandles.Any() ? weekCandles.Max(c => c.High) : dailyData.High;
            var weekLow = weekCandles.Any() ? weekCandles.Min(c => c.Low) : dailyData.Low;
            var weekOpen = weekCandles.Any() ? weekCandles.First().Open : dailyData.Open;
            var weekClose = weekCandles.Any() ? weekCandles.Last().Close : dailyData.Close;

            report.Indicators = BuildIndicatorSnapshot(dailyData, dailyCandles, candles15m, currentPrice);

            // Weekly trend: based on DAILY candles (each daily candle = 1 bar in weekly view)
            report.Trend = BuildWeeklyTrendStructure(dailyCandles, weekCandles, currentPrice);

            report.Levels = BuildWeeklyLevels(dailyData, dailyCandles, weekHigh, weekLow, currentPrice);
            report.Verdict = BuildWeeklyVerdict(report.Indicators, report.Trend, weekOpen, weekClose, weekHigh, weekLow);

            // Weekly candle pattern (from this week's OHLC)
            var (weekPattern, weekType) = DetectCandlePattern(weekOpen, weekHigh, weekLow, weekClose);
            report.Verdict.CandlePattern = weekPattern;
            report.Verdict.CandleType = weekType;

            report.Plan = BuildGamePlan(report.Verdict, report.Indicators, report.Levels, report.Trend, currentPrice);

            // VIX for weekly
            try
            {
                var latestVix = await _unitOfWork.VIXRepository.GetLatestAsync();
                if (latestVix != null)
                {
                    var vixValue = latestVix.Close;
                    report.Indicators.VIX = new IndicatorValue
                    {
                        Name = "India VIX",
                        Value = vixValue,
                        Signal = vixValue > 20 ? "high_fear" : vixValue > 15 ? "moderate" : "low_complacent",
                        Interpretation = vixValue > 20
                            ? $"{vixValue:F1} — HIGH FEAR (expect big moves, widen SL, reduce size)"
                            : vixValue > 15
                            ? $"{vixValue:F1} — MODERATE (normal volatility, standard rules apply)"
                            : $"{vixValue:F1} — LOW/COMPLACENT (expect range-bound, tight SL works)"
                    };
                }
            }
            catch { }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating weekly analysis for {Symbol}", symbol);
            report.Verdict.Summary = "Error generating weekly analysis";
        }

        return report;
    }


    /// <summary>
    /// Generate MONTHLY analysis — big picture + system performance.
    /// </summary>
    public async Task<AnalysisReport> GenerateMonthlyAnalysisAsync(string symbol)
    {
        var today = DateTime.UtcNow.Date;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);

        var report = new AnalysisReport
        {
            Symbol = symbol,
            Period = "Monthly",
            GeneratedAt = DateTime.UtcNow,
            PeriodStart = monthStart,
            PeriodEnd = monthEnd
        };

        try
        {
            var dailyCandles = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol, TimeFrame.Daily, 90);
            var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);
            var candles15m = await _unitOfWork.CandleRepository.GetLatestCandlesAsync(symbol, TimeFrame.FifteenMinute, 200);

            if (dailyCandles.Count < 20 || dailyData == null)
            {
                report.Verdict.Summary = "Insufficient data for monthly analysis";
                return report;
            }

            var currentPrice = dailyCandles.Last().Close;

            // Monthly candle from daily data
            var monthCandles = dailyCandles.Where(c => c.Timestamp.Date >= monthStart && c.Timestamp.Date <= monthEnd).ToList();
            var monthHigh = monthCandles.Any() ? monthCandles.Max(c => c.High) : dailyData.High;
            var monthLow = monthCandles.Any() ? monthCandles.Min(c => c.Low) : dailyData.Low;
            var monthOpen = monthCandles.Any() ? monthCandles.First().Open : dailyData.MonthlyOpen;
            var monthClose = monthCandles.Any() ? monthCandles.Last().Close : dailyData.Close;

            report.Indicators = BuildIndicatorSnapshot(dailyData, dailyCandles, candles15m, currentPrice);

            // Monthly trend: based on DAILY candles over 2-3 months
            report.Trend = BuildMonthlyTrendStructure(dailyCandles, monthCandles, currentPrice);

            report.Levels = BuildMonthlyLevels(dailyData, dailyCandles, monthHigh, monthLow, currentPrice);
            report.Verdict = BuildMonthlyVerdict(report.Indicators, report.Trend, monthOpen, monthClose, monthHigh, monthLow);

            // Monthly candle pattern (from this month's OHLC)
            var (monthPattern, monthType) = DetectCandlePattern(monthOpen, monthHigh, monthLow, monthClose);
            report.Verdict.CandlePattern = monthPattern;
            report.Verdict.CandleType = monthType;

            report.Plan = BuildGamePlan(report.Verdict, report.Indicators, report.Levels, report.Trend, currentPrice);

            // VIX for monthly
            try
            {
                var latestVix = await _unitOfWork.VIXRepository.GetLatestAsync();
                if (latestVix != null)
                {
                    var vixValue = latestVix.Close;
                    report.Indicators.VIX = new IndicatorValue
                    {
                        Name = "India VIX",
                        Value = vixValue,
                        Signal = vixValue > 20 ? "high_fear" : vixValue > 15 ? "moderate" : "low_complacent",
                        Interpretation = vixValue > 20
                            ? $"{vixValue:F1} — HIGH FEAR (expect big moves, widen SL, reduce size)"
                            : vixValue > 15
                            ? $"{vixValue:F1} — MODERATE (normal volatility, standard rules apply)"
                            : $"{vixValue:F1} — LOW/COMPLACENT (expect range-bound, tight SL works)"
                    };
                }
            }
            catch { }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating monthly analysis for {Symbol}", symbol);
            report.Verdict.Summary = "Error generating monthly analysis";
        }

        return report;
    }


    // ===== PRIVATE HELPER METHODS =====

    private IndicatorSnapshot BuildIndicatorSnapshot(
        DailyData dailyData,
        IReadOnlyList<Candle> dailyCandles,
        IReadOnlyList<Candle> candles15m,
        decimal currentPrice)
    {
        var ema20 = dailyData.EMA20;
        var ema50 = dailyData.EMA50;
        var atr = dailyData.ATR14;
        var adx = dailyData.ADX14;
        var rsi = dailyData.RSI14;
        var vwap = dailyData.VWAP;

        var priceVsEma20 = ema20 > 0 ? Math.Round((currentPrice - ema20) / ema20 * 100, 2) : 0;
        var priceVsEma50 = ema50 > 0 ? Math.Round((currentPrice - ema50) / ema50 * 100, 2) : 0;

        return new IndicatorSnapshot
        {
            CurrentPrice = currentPrice,
            EMA20 = new IndicatorValue
            {
                Name = "EMA 20",
                Value = ema20,
                Signal = priceVsEma20 > 0.5m ? "bullish" : priceVsEma20 < -0.5m ? "bearish" : "neutral",
                Interpretation = priceVsEma20 > 0.5m
                    ? $"{currentPrice:F0} above EMA20 ({ema20:F0}) by {priceVsEma20:F1}% — BULLISH"
                    : priceVsEma20 < -0.5m
                    ? $"{currentPrice:F0} below EMA20 ({ema20:F0}) by {Math.Abs(priceVsEma20):F1}% — BEARISH"
                    : $"{currentPrice:F0} near EMA20 ({ema20:F0}) — NEUTRAL zone"
            },
            EMA50 = new IndicatorValue
            {
                Name = "EMA 50",
                Value = ema50,
                Signal = priceVsEma50 > 0 ? "bullish" : "bearish",
                Interpretation = ema50 > 0
                    ? $"{ema50:F0} ({(priceVsEma50 > 0 ? "rising" : "falling")} = medium-term {(priceVsEma50 > 0 ? "bullish" : "bearish")})"
                    : "Not available"
            },
            ATR14 = new IndicatorValue
            {
                Name = "ATR 14",
                Value = atr,
                Signal = atr > 50 ? "high" : atr > 30 ? "normal" : "low",
                Interpretation = $"{atr:F0} pts — SL = {atr:F0}pts, T1 = {atr * 1.5m:F0}pts"
            },
            ADX = new IndicatorValue
            {
                Name = "ADX",
                Value = adx,
                Signal = adx >= 30 ? "strong_trend" : adx >= 20 ? "trending" : "weak",
                Interpretation = adx >= 30
                    ? $"{adx:F0} — STRONG TREND (momentum present, trend trades work)"
                    : adx >= 20
                    ? $"{adx:F0} — TRENDING (directional movement, setups active)"
                    : $"{adx:F0} — WEAK/CHOPPY (avoid trend trades, range scalps only)"
            },
            RSI = new IndicatorValue
            {
                Name = "RSI 14",
                Value = rsi,
                Signal = rsi >= 70 ? "overbought" : rsi <= 30 ? "oversold" : rsi >= 55 ? "bullish" : rsi <= 45 ? "bearish" : "neutral",
                Interpretation = rsi >= 70
                    ? $"{rsi:F0} — OVERBOUGHT (expect pullback, don't chase longs)"
                    : rsi <= 30
                    ? $"{rsi:F0} — OVERSOLD (expect bounce, look for reversal)"
                    : rsi >= 55
                    ? $"{rsi:F0} — Bullish zone (healthy, trend can continue)"
                    : rsi <= 45
                    ? $"{rsi:F0} — Bearish zone (sellers in control)"
                    : $"{rsi:F0} — Neutral (no directional edge from RSI)"
            },
            VWAP = new IndicatorValue
            {
                Name = "VWAP",
                Value = vwap,
                Signal = currentPrice > vwap ? "bullish" : "bearish",
                Interpretation = vwap > 0
                    ? currentPrice > vwap
                        ? $"{vwap:F0} — Price ABOVE VWAP (institutional buying, bullish)"
                        : $"{vwap:F0} — Price BELOW VWAP (institutional selling, bearish)"
                    : "VWAP not available (pre-market)"
            },
            VIX = new IndicatorValue
            {
                Name = "India VIX",
                Value = 0, // Will be populated below
                Signal = "neutral",
                Interpretation = "VIX data loads during market hours"
            },
            Regime = dailyData.ADX14 >= 30
                ? "STRONG TRENDING"
                : dailyData.ADX14 >= 20
                ? "TRENDING"
                : "CHOPPY/RANGE",
            RegimeDuration = "Current session"
        };
    }


    private TrendStructure BuildTrendStructure(
        IReadOnlyList<Candle> dailyCandles,
        IReadOnlyList<Candle> candles15m,
        decimal currentPrice)
    {
        var structure = new TrendStructure();

        // Daily trend
        if (dailyCandles.Count >= 20)
        {
            var dailyEma = _indicatorService.CalculateEMA(dailyCandles, 20);
            var pctFromEma = dailyEma > 0 ? (currentPrice - dailyEma) / dailyEma * 100 : 0;
            structure.Daily = new TrendDetail
            {
                Direction = pctFromEma > 0.5m ? "BULLISH" : pctFromEma < -0.5m ? "BEARISH" : "NEUTRAL",
                Reason = $"Price vs EMA20: {pctFromEma:+0.0;-0.0}%",
                EmaValue = dailyEma,
                PriceVsEma = pctFromEma
            };
        }

        // Hourly trend (build from 15m)
        if (candles15m.Count >= 16)
        {
            var hourlyCandles = MultiTimeframeAnalyzer.Build1HourCandles(candles15m);
            if (hourlyCandles.Count >= 4)
            {
                var last4 = hourlyCandles.TakeLast(4).ToList();
                var isHH = last4[3].High > last4[2].High && last4[2].High > last4[1].High;
                var isHL = last4[3].Low > last4[2].Low && last4[2].Low > last4[1].Low;
                var isLH = last4[3].High < last4[2].High && last4[2].High < last4[1].High;
                var isLL = last4[3].Low < last4[2].Low && last4[2].Low < last4[1].Low;

                string hourlyDir = "RANGE";
                string hourlyReason = "No clear HH/HL or LH/LL pattern";
                if (isHH && isHL) { hourlyDir = "BULLISH"; hourlyReason = $"HH: {last4[3].High:F0} + HL: {last4[3].Low:F0} = UPTREND"; }
                else if (isLH && isLL) { hourlyDir = "BEARISH"; hourlyReason = $"LH: {last4[3].High:F0} + LL: {last4[3].Low:F0} = DOWNTREND"; }

                structure.Hourly = new TrendDetail
                {
                    Direction = hourlyDir,
                    Reason = hourlyReason,
                    EmaValue = hourlyCandles.Count >= 20 ? _indicatorService.CalculateEMA(hourlyCandles, 20) : 0
                };

                structure.MarketStructure = hourlyReason;
            }
        }

        // 15-min trend
        if (candles15m.Count >= 20)
        {
            var ema15 = _indicatorService.CalculateEMA(candles15m, 20);
            var pct15 = ema15 > 0 ? (currentPrice - ema15) / ema15 * 100 : 0;
            structure.FifteenMin = new TrendDetail
            {
                Direction = pct15 > 0.3m ? "BULLISH" : pct15 < -0.3m ? "BEARISH" : "NEUTRAL",
                Reason = $"Price vs 15M EMA20: {pct15:+0.0;-0.0}%",
                EmaValue = ema15,
                PriceVsEma = pct15
            };
        }

        // Alignment
        var dirs = new[] { structure.Daily.Direction, structure.Hourly.Direction, structure.FifteenMin.Direction };
        var bullCount = dirs.Count(d => d == "BULLISH");
        var bearCount = dirs.Count(d => d == "BEARISH");

        structure.Alignment = bullCount == 3 || bearCount == 3 ? "ALIGNED"
            : bullCount >= 2 || bearCount >= 2 ? "PARTIAL"
            : (bullCount > 0 && bearCount > 0) ? "CONFLICTING"
            : "MIXED";

        return structure;
    }

    /// <summary>
    /// Weekly Trend Structure — uses DAILY candles as bars.
    /// Daily = Weekly EMA20 (20-day = ~4 weeks)
    /// 1 Hour = Daily candle pattern (last 5 daily candles = this week)
    /// 15 Min = Not applicable (shows as intraday trend from 15m)
    /// </summary>
    private TrendStructure BuildWeeklyTrendStructure(
        IReadOnlyList<Candle> dailyCandles,
        IReadOnlyList<Candle> weekCandles,
        decimal currentPrice)
    {
        var structure = new TrendStructure();

        // Weekly bias: Price vs 20-day EMA (represents ~4 weeks of trend)
        if (dailyCandles.Count >= 20)
        {
            var ema20 = _indicatorService.CalculateEMA(dailyCandles, 20);
            var pct = ema20 > 0 ? (currentPrice - ema20) / ema20 * 100 : 0;
            structure.Daily = new TrendDetail
            {
                Direction = pct > 0.8m ? "BULLISH" : pct < -0.8m ? "BEARISH" : "NEUTRAL",
                Reason = $"Price vs 20-Day EMA: {pct:+0.0;-0.0}% (weekly trend gauge)",
                EmaValue = ema20,
                PriceVsEma = pct
            };
        }

        // Week's internal structure: HH/HL or LH/LL from this week's daily candles
        if (weekCandles.Count >= 3)
        {
            var last = weekCandles.TakeLast(Math.Min(4, weekCandles.Count)).ToList();
            var isHH = last.Count >= 3 && last[^1].High > last[^2].High && last[^2].High > last[^3].High;
            var isHL = last.Count >= 3 && last[^1].Low > last[^2].Low && last[^2].Low > last[^3].Low;
            var isLH = last.Count >= 3 && last[^1].High < last[^2].High && last[^2].High < last[^3].High;
            var isLL = last.Count >= 3 && last[^1].Low < last[^2].Low && last[^2].Low < last[^3].Low;

            string dir = "RANGE";
            string reason = "No clear weekly HH/HL or LH/LL";
            if (isHH && isHL) { dir = "BULLISH"; reason = $"Weekly HH: {last[^1].High:F0} + HL: {last[^1].Low:F0}"; }
            else if (isLH && isLL) { dir = "BEARISH"; reason = $"Weekly LH: {last[^1].High:F0} + LL: {last[^1].Low:F0}"; }

            structure.Hourly = new TrendDetail { Direction = dir, Reason = reason };
            structure.MarketStructure = reason;
        }

        // 50-day EMA trend (longer-term context for weekly view)
        if (dailyCandles.Count >= 50)
        {
            var ema50 = _indicatorService.CalculateEMA(dailyCandles, 50);
            var pct50 = ema50 > 0 ? (currentPrice - ema50) / ema50 * 100 : 0;
            structure.FifteenMin = new TrendDetail
            {
                Direction = pct50 > 1.0m ? "BULLISH" : pct50 < -1.0m ? "BEARISH" : "NEUTRAL",
                Reason = $"Price vs 50-Day EMA: {pct50:+0.0;-0.0}% (medium-term)",
                EmaValue = ema50,
                PriceVsEma = pct50
            };
        }

        var dirs = new[] { structure.Daily.Direction, structure.Hourly.Direction, structure.FifteenMin.Direction };
        var bullCount = dirs.Count(d => d == "BULLISH");
        var bearCount = dirs.Count(d => d == "BEARISH");
        structure.Alignment = bullCount == 3 || bearCount == 3 ? "ALIGNED"
            : bullCount >= 2 || bearCount >= 2 ? "PARTIAL"
            : (bullCount > 0 && bearCount > 0) ? "CONFLICTING" : "MIXED";

        return structure;
    }

    /// <summary>
    /// Monthly Trend Structure — uses DAILY candles over 2-3 months.
    /// Daily = 50-day EMA (represents ~2.5 months of trend)
    /// 1 Hour = Monthly candle internal structure (HH/HL from daily bars within month)
    /// 15 Min = 200-day EMA relationship (long-term context)
    /// </summary>
    private TrendStructure BuildMonthlyTrendStructure(
        IReadOnlyList<Candle> dailyCandles,
        IReadOnlyList<Candle> monthCandles,
        decimal currentPrice)
    {
        var structure = new TrendStructure();

        // Monthly bias: Price vs 50-day EMA
        if (dailyCandles.Count >= 50)
        {
            var ema50 = _indicatorService.CalculateEMA(dailyCandles, 50);
            var pct = ema50 > 0 ? (currentPrice - ema50) / ema50 * 100 : 0;
            structure.Daily = new TrendDetail
            {
                Direction = pct > 1.5m ? "BULLISH" : pct < -1.5m ? "BEARISH" : "NEUTRAL",
                Reason = $"Price vs 50-Day EMA: {pct:+0.0;-0.0}% (monthly trend gauge)",
                EmaValue = ema50,
                PriceVsEma = pct
            };
        }

        // Month's internal structure from daily candles
        if (monthCandles.Count >= 5)
        {
            var first5 = monthCandles.Take(5).ToList();
            var last5 = monthCandles.TakeLast(5).ToList();
            var earlyHigh = first5.Max(c => c.High);
            var earlyLow = first5.Min(c => c.Low);
            var lateHigh = last5.Max(c => c.High);
            var lateLow = last5.Min(c => c.Low);

            string dir = "RANGE";
            string reason = "Month in consolidation range";
            if (lateHigh > earlyHigh && lateLow > earlyLow) { dir = "BULLISH"; reason = $"Monthly making higher highs ({earlyHigh:F0} → {lateHigh:F0})"; }
            else if (lateHigh < earlyHigh && lateLow < earlyLow) { dir = "BEARISH"; reason = $"Monthly making lower lows ({earlyLow:F0} → {lateLow:F0})"; }

            structure.Hourly = new TrendDetail { Direction = dir, Reason = reason };
            structure.MarketStructure = reason;
        }

        // 20-day EMA for recent momentum within the month
        if (dailyCandles.Count >= 20)
        {
            var ema20 = _indicatorService.CalculateEMA(dailyCandles, 20);
            var pct20 = ema20 > 0 ? (currentPrice - ema20) / ema20 * 100 : 0;
            structure.FifteenMin = new TrendDetail
            {
                Direction = pct20 > 0.5m ? "BULLISH" : pct20 < -0.5m ? "BEARISH" : "NEUTRAL",
                Reason = $"Price vs 20-Day EMA: {pct20:+0.0;-0.0}% (recent momentum)",
                EmaValue = ema20,
                PriceVsEma = pct20
            };
        }

        var dirs = new[] { structure.Daily.Direction, structure.Hourly.Direction, structure.FifteenMin.Direction };
        var bullCount = dirs.Count(d => d == "BULLISH");
        var bearCount = dirs.Count(d => d == "BEARISH");
        structure.Alignment = bullCount == 3 || bearCount == 3 ? "ALIGNED"
            : bullCount >= 2 || bearCount >= 2 ? "PARTIAL"
            : (bullCount > 0 && bearCount > 0) ? "CONFLICTING" : "MIXED";

        return structure;
    }


    private KeyLevels BuildKeyLevels(
        DailyData dailyData,
        IReadOnlyList<Candle> dailyCandles,
        IReadOnlyList<Candle> candles15m,
        decimal currentPrice)
    {
        var levels = new KeyLevels();

        // S/R from 15m candles
        var srLevels = _srEngine.CalculateLevels(candles15m);
        foreach (var sr in srLevels)
        {
            var priceLevel = new PriceLevel
            {
                Price = Math.Round(sr.Price, 0),
                Touches = sr.TouchCount,
                Strength = sr.TouchCount >= 4 ? "STRONG" : sr.TouchCount >= 3 ? "MODERATE" : "WEAK",
                Type = sr.Price > currentPrice ? "R" : "S",
                Label = $"{(sr.Price > currentPrice ? "Resistance" : "Support")} — {sr.TouchCount} touches"
            };

            if (sr.Price > currentPrice)
                levels.Resistance.Add(priceLevel);
            else
                levels.Support.Add(priceLevel);
        }

        // Add PDH/PDL as key levels
        if (dailyData.PDH > 0)
        {
            levels.Resistance.Add(new PriceLevel { Price = dailyData.PDH, Label = "Previous Day High (PDH)", Type = "R", Strength = "STRONG", Touches = 1 });
            levels.Support.Add(new PriceLevel { Price = dailyData.PDL, Label = "Previous Day Low (PDL)", Type = "S", Strength = "STRONG", Touches = 1 });
        }

        // Sort levels
        levels.Resistance = levels.Resistance.OrderBy(l => l.Price).Take(5).ToList();
        levels.Support = levels.Support.OrderByDescending(l => l.Price).Take(5).ToList();

        // Pivot Points (Classic)
        var pivot = (dailyData.PDH + dailyData.PDL + dailyData.Close) / 3;
        levels.Pivots = new PivotLevels
        {
            Pivot = Math.Round(pivot, 0),
            S1 = Math.Round(2 * pivot - dailyData.PDH, 0),
            S2 = Math.Round(pivot - (dailyData.PDH - dailyData.PDL), 0),
            R1 = Math.Round(2 * pivot - dailyData.PDL, 0),
            R2 = Math.Round(pivot + (dailyData.PDH - dailyData.PDL), 0)
        };

        // Fibonacci
        var fibHigh = dailyData.PDH;
        var fibLow = dailyData.PDL;
        var fibRange = fibHigh - fibLow;
        var isBullish = currentPrice > (fibHigh + fibLow) / 2;

        levels.Fibonacci = new FibLevels
        {
            High = fibHigh,
            Low = fibLow,
            Direction = isBullish ? "Bullish retracement (buy dips)" : "Bearish retracement (sell rallies)",
            Level236 = Math.Round(isBullish ? fibHigh - fibRange * 0.236m : fibLow + fibRange * 0.236m, 0),
            Level382 = Math.Round(isBullish ? fibHigh - fibRange * 0.382m : fibLow + fibRange * 0.382m, 0),
            Level500 = Math.Round(isBullish ? fibHigh - fibRange * 0.500m : fibLow + fibRange * 0.500m, 0),
            Level618 = Math.Round(isBullish ? fibHigh - fibRange * 0.618m : fibLow + fibRange * 0.618m, 0),
            Level786 = Math.Round(isBullish ? fibHigh - fibRange * 0.786m : fibLow + fibRange * 0.786m, 0)
        };

        return levels;
    }


    private KeyLevels BuildWeeklyLevels(DailyData dailyData, IReadOnlyList<Candle> dailyCandles, decimal weekHigh, decimal weekLow, decimal currentPrice)
    {
        var levels = new KeyLevels();

        // S/R from daily candles (higher timeframe S/R for weekly view)
        var srLevels = _srEngine.CalculateLevels(dailyCandles);
        foreach (var sr in srLevels)
        {
            var priceLevel = new PriceLevel
            {
                Price = Math.Round(sr.Price, 0),
                Touches = sr.TouchCount,
                Strength = sr.TouchCount >= 4 ? "STRONG" : sr.TouchCount >= 3 ? "MODERATE" : "WEAK",
                Type = sr.Price > currentPrice ? "R" : "S",
                Label = $"{(sr.Price > currentPrice ? "Resistance" : "Support")} — {sr.TouchCount} touches (daily S/R)"
            };
            if (sr.Price > currentPrice) levels.Resistance.Add(priceLevel);
            else levels.Support.Add(priceLevel);
        }

        // Add week high/low as key levels
        levels.Resistance.Insert(0, new PriceLevel { Price = weekHigh, Label = "This Week's High", Type = "R", Strength = "STRONG", Touches = 1 });
        levels.Support.Insert(0, new PriceLevel { Price = weekLow, Label = "This Week's Low", Type = "S", Strength = "STRONG", Touches = 1 });

        levels.Resistance = levels.Resistance.OrderBy(l => l.Price).Take(5).ToList();
        levels.Support = levels.Support.OrderByDescending(l => l.Price).Take(5).ToList();

        // WEEKLY Pivot Points (from this week's range)
        var pivot = (weekHigh + weekLow + currentPrice) / 3;
        levels.Pivots = new PivotLevels
        {
            Pivot = Math.Round(pivot, 0),
            S1 = Math.Round(2 * pivot - weekHigh, 0),
            S2 = Math.Round(pivot - (weekHigh - weekLow), 0),
            R1 = Math.Round(2 * pivot - weekLow, 0),
            R2 = Math.Round(pivot + (weekHigh - weekLow), 0)
        };

        // WEEKLY Fibonacci (from this week's range)
        var fibRange = weekHigh - weekLow;
        var isBullish = currentPrice > (weekHigh + weekLow) / 2;
        levels.Fibonacci = new FibLevels
        {
            High = weekHigh,
            Low = weekLow,
            Direction = isBullish ? "Weekly bullish retracement" : "Weekly bearish retracement",
            Level236 = Math.Round(isBullish ? weekHigh - fibRange * 0.236m : weekLow + fibRange * 0.236m, 0),
            Level382 = Math.Round(isBullish ? weekHigh - fibRange * 0.382m : weekLow + fibRange * 0.382m, 0),
            Level500 = Math.Round(isBullish ? weekHigh - fibRange * 0.500m : weekLow + fibRange * 0.500m, 0),
            Level618 = Math.Round(isBullish ? weekHigh - fibRange * 0.618m : weekLow + fibRange * 0.618m, 0),
            Level786 = Math.Round(isBullish ? weekHigh - fibRange * 0.786m : weekLow + fibRange * 0.786m, 0)
        };

        return levels;
    }

    private KeyLevels BuildMonthlyLevels(DailyData dailyData, IReadOnlyList<Candle> dailyCandles, decimal monthHigh, decimal monthLow, decimal currentPrice)
    {
        var levels = new KeyLevels();

        // S/R from daily candles (monthly perspective — wider view)
        var srLevels = _srEngine.CalculateLevels(dailyCandles);
        foreach (var sr in srLevels)
        {
            var priceLevel = new PriceLevel
            {
                Price = Math.Round(sr.Price, 0),
                Touches = sr.TouchCount,
                Strength = sr.TouchCount >= 4 ? "STRONG" : sr.TouchCount >= 3 ? "MODERATE" : "WEAK",
                Type = sr.Price > currentPrice ? "R" : "S",
                Label = $"{(sr.Price > currentPrice ? "Resistance" : "Support")} — {sr.TouchCount} touches (monthly S/R)"
            };
            if (sr.Price > currentPrice) levels.Resistance.Add(priceLevel);
            else levels.Support.Add(priceLevel);
        }

        // Add month high/low as key levels
        levels.Resistance.Insert(0, new PriceLevel { Price = monthHigh, Label = "Monthly High", Type = "R", Strength = "STRONG", Touches = 1 });
        levels.Support.Insert(0, new PriceLevel { Price = monthLow, Label = "Monthly Low", Type = "S", Strength = "STRONG", Touches = 1 });

        levels.Resistance = levels.Resistance.OrderBy(l => l.Price).Take(5).ToList();
        levels.Support = levels.Support.OrderByDescending(l => l.Price).Take(5).ToList();

        // MONTHLY Pivot Points (from this month's range)
        var pivot = (monthHigh + monthLow + currentPrice) / 3;
        levels.Pivots = new PivotLevels
        {
            Pivot = Math.Round(pivot, 0),
            S1 = Math.Round(2 * pivot - monthHigh, 0),
            S2 = Math.Round(pivot - (monthHigh - monthLow), 0),
            R1 = Math.Round(2 * pivot - monthLow, 0),
            R2 = Math.Round(pivot + (monthHigh - monthLow), 0)
        };

        // MONTHLY Fibonacci (from this month's range)
        var fibRange = monthHigh - monthLow;
        var isBullish = currentPrice > (monthHigh + monthLow) / 2;
        levels.Fibonacci = new FibLevels
        {
            High = monthHigh,
            Low = monthLow,
            Direction = isBullish ? "Monthly bullish retracement" : "Monthly bearish retracement",
            Level236 = Math.Round(isBullish ? monthHigh - fibRange * 0.236m : monthLow + fibRange * 0.236m, 0),
            Level382 = Math.Round(isBullish ? monthHigh - fibRange * 0.382m : monthLow + fibRange * 0.382m, 0),
            Level500 = Math.Round(isBullish ? monthHigh - fibRange * 0.500m : monthLow + fibRange * 0.500m, 0),
            Level618 = Math.Round(isBullish ? monthHigh - fibRange * 0.618m : monthLow + fibRange * 0.618m, 0),
            Level786 = Math.Round(isBullish ? monthHigh - fibRange * 0.786m : monthLow + fibRange * 0.786m, 0)
        };

        return levels;
    }


    private AnalysisVerdict BuildVerdict(IndicatorSnapshot indicators, TrendStructure trend, KeyLevels levels, decimal currentPrice)
    {
        var verdict = new AnalysisVerdict();

        // Score bias from multiple indicators
        int bullPoints = 0, bearPoints = 0;

        if (indicators.EMA20.Signal == "bullish") bullPoints += 2; else if (indicators.EMA20.Signal == "bearish") bearPoints += 2;
        if (indicators.EMA50.Signal == "bullish") bullPoints += 1; else if (indicators.EMA50.Signal == "bearish") bearPoints += 1;
        if (indicators.VWAP.Signal == "bullish") bullPoints += 2; else if (indicators.VWAP.Signal == "bearish") bearPoints += 2;
        if (indicators.RSI.Signal == "bullish") bullPoints += 1; else if (indicators.RSI.Signal == "bearish") bearPoints += 1;
        if (indicators.ADX.Signal == "strong_trend" || indicators.ADX.Signal == "trending") { /* amplifies direction */ }

        if (trend.Daily.Direction == "BULLISH") bullPoints += 2; else if (trend.Daily.Direction == "BEARISH") bearPoints += 2;
        if (trend.Hourly.Direction == "BULLISH") bullPoints += 2; else if (trend.Hourly.Direction == "BEARISH") bearPoints += 2;
        if (trend.FifteenMin.Direction == "BULLISH") bullPoints += 1; else if (trend.FifteenMin.Direction == "BEARISH") bearPoints += 1;

        var totalPoints = bullPoints + bearPoints;
        var confidence = totalPoints > 0 ? (int)(Math.Max(bullPoints, bearPoints) / (decimal)totalPoints * 100) : 50;

        if (bullPoints > bearPoints + 2)
        {
            var keySupport = levels.Support.FirstOrDefault()?.Price ?? (currentPrice - indicators.ATR14.Value);
            verdict.Bias = "BULLISH";
            verdict.Confidence = confidence;
            verdict.Summary = $"BULLISH above {keySupport:F0}";
            verdict.ActionLine = $"Buy dips near {keySupport:F0}-{keySupport + indicators.ATR14.Value * 0.3m:F0}. Avoid shorts unless below {keySupport - indicators.ATR14.Value:F0}.";
            verdict.InvalidationLevel = $"Bias flips BEARISH below {keySupport - indicators.ATR14.Value:F0}";
        }
        else if (bearPoints > bullPoints + 2)
        {
            var keyResistance = levels.Resistance.FirstOrDefault()?.Price ?? (currentPrice + indicators.ATR14.Value);
            verdict.Bias = "BEARISH";
            verdict.Confidence = confidence;
            verdict.Summary = $"BEARISH below {keyResistance:F0}";
            verdict.ActionLine = $"Sell rallies near {keyResistance - indicators.ATR14.Value * 0.3m:F0}-{keyResistance:F0}. Avoid longs unless above {keyResistance + indicators.ATR14.Value:F0}.";
            verdict.InvalidationLevel = $"Bias flips BULLISH above {keyResistance + indicators.ATR14.Value:F0}";
        }
        else
        {
            verdict.Bias = "NEUTRAL";
            verdict.Confidence = confidence;
            verdict.Summary = $"NEUTRAL — range {levels.Support.FirstOrDefault()?.Price:F0} to {levels.Resistance.FirstOrDefault()?.Price:F0}";
            verdict.ActionLine = "Trade both sides at range extremes. Wait for breakout for directional bias.";
            verdict.InvalidationLevel = "Breakout above/below range establishes new bias";
        }

        return verdict;
    }


    private AnalysisVerdict BuildWeeklyVerdict(IndicatorSnapshot indicators, TrendStructure trend, decimal weekOpen, decimal weekClose, decimal weekHigh, decimal weekLow)
    {
        var weekChange = weekOpen > 0 ? (weekClose - weekOpen) / weekOpen * 100 : 0;
        var weekRange = weekHigh - weekLow;
        var weekBody = Math.Abs(weekClose - weekOpen);
        var bodyRatio = weekRange > 0 ? weekBody / weekRange : 0;

        // Candle pattern classification (strict — real marubozu has almost no wicks)
        string candleType;
        if (bodyRatio > 0.9m && Math.Abs(weekChange) > 1.5m)
            candleType = weekClose > weekOpen ? "BULLISH MARUBOZU (strong conviction)" : "BEARISH MARUBOZU (strong selling)";
        else if (bodyRatio > 0.7m && Math.Abs(weekChange) > 1.0m)
            candleType = weekClose > weekOpen ? "Strong Bullish candle" : "Strong Bearish candle";
        else if (bodyRatio > 0.4m)
            candleType = weekClose > weekOpen ? "Bullish candle" : "Bearish candle";
        else if (bodyRatio < 0.15m)
            candleType = "Doji (indecision — no clear winner)";
        else if (bodyRatio < 0.3m && (weekHigh - Math.Max(weekOpen, weekClose)) > weekBody * 2)
            candleType = "Shooting Star / Hanging Man (reversal warning)";
        else if (bodyRatio < 0.3m && (Math.Min(weekOpen, weekClose) - weekLow) > weekBody * 2)
            candleType = weekClose > weekOpen ? "Hammer (bullish reversal)" : "Inverted Hammer";
        else
            candleType = Math.Abs(weekChange) < 0.3m ? "Spinning Top (indecision)" : (weekClose > weekOpen ? "Bullish candle" : "Bearish candle");

        var verdict = BuildVerdict(indicators, trend, new KeyLevels(), weekClose);
        verdict.Summary = $"{verdict.Bias} | {weekChange:+0.0;-0.0}% ({weekClose - weekOpen:+0;-0} pts) | {candleType}";
        verdict.ActionLine = weekChange > 0
            ? $"Bullish week. Expect continuation unless {weekLow:F0} breaks. Buy pullbacks to {weekLow + weekRange * 0.382m:F0}."
            : weekChange < 0
            ? $"Bearish week. Expect continuation unless {weekHigh:F0} breaks. Sell rallies to {weekHigh - weekRange * 0.382m:F0}."
            : "Flat week. Wait for Monday's direction to establish bias.";

        return verdict;
    }

    private AnalysisVerdict BuildMonthlyVerdict(IndicatorSnapshot indicators, TrendStructure trend, decimal monthOpen, decimal monthClose, decimal monthHigh, decimal monthLow)
    {
        var monthChange = monthOpen > 0 ? (monthClose - monthOpen) / monthOpen * 100 : 0;
        var monthRange = monthHigh - monthLow;

        var verdict = BuildVerdict(indicators, trend, new KeyLevels(), monthClose);
        verdict.Summary = $"{verdict.Bias} | {monthChange:+0.0;-0.0}% this month | Range: {monthLow:F0} - {monthHigh:F0} ({monthRange:F0} pts)";
        verdict.ActionLine = monthChange > 1.5m
            ? $"Strong bullish month. Expect pullback to {monthHigh - monthRange * 0.382m:F0} before next leg. Trail stops on longs."
            : monthChange < -1.5m
            ? $"Strong bearish month. Expect relief rally to {monthLow + monthRange * 0.382m:F0}. Trail stops on shorts."
            : "Consolidation month. Range-bound strategies preferred. Watch for breakout direction.";

        return verdict;
    }


    private GamePlan BuildGamePlan(AnalysisVerdict verdict, IndicatorSnapshot indicators, KeyLevels levels, TrendStructure trend, decimal currentPrice)
    {
        var atr = indicators.ATR14.Value > 0 ? indicators.ATR14.Value : 35m;
        var plan = new GamePlan();

        var nearestSupport = levels.Support.FirstOrDefault()?.Price ?? (currentPrice - atr);
        var nearestResistance = levels.Resistance.FirstOrDefault()?.Price ?? (currentPrice + atr);

        if (verdict.Bias == "BULLISH")
        {
            plan.BuyZone = $"{nearestSupport:F0} - {nearestSupport + atr * 0.3m:F0}";
            plan.SellZone = "Not recommended (bullish bias)";
            plan.Target1 = nearestResistance;
            plan.Target2 = nearestResistance + atr;
            plan.StopLoss = nearestSupport - atr;
            plan.RiskReward = $"1:{Math.Round((nearestResistance - nearestSupport) / atr, 1)}";
            plan.AvoidList.Add($"Shorts above {nearestSupport:F0}");
            plan.AvoidList.Add($"Chasing longs above {nearestResistance:F0} without breakout confirmation");
            plan.WatchList.Add($"{nearestResistance:F0} for breakout → next target {plan.Target2:F0}");
            plan.WatchList.Add($"{nearestSupport:F0} holding as support (buy zone)");
        }
        else if (verdict.Bias == "BEARISH")
        {
            plan.BuyZone = "Not recommended (bearish bias)";
            plan.SellZone = $"{nearestResistance - atr * 0.3m:F0} - {nearestResistance:F0}";
            plan.Target1 = nearestSupport;
            plan.Target2 = nearestSupport - atr;
            plan.StopLoss = nearestResistance + atr;
            plan.RiskReward = $"1:{Math.Round((nearestResistance - nearestSupport) / atr, 1)}";
            plan.AvoidList.Add($"Longs below {nearestResistance:F0}");
            plan.AvoidList.Add($"Chasing shorts below {nearestSupport:F0} without breakdown confirmation");
            plan.WatchList.Add($"{nearestSupport:F0} for breakdown → next target {plan.Target2:F0}");
            plan.WatchList.Add($"{nearestResistance:F0} as resistance (sell zone)");
        }
        else
        {
            plan.BuyZone = $"{nearestSupport:F0} (range bottom)";
            plan.SellZone = $"{nearestResistance:F0} (range top)";
            plan.Target1 = nearestResistance;
            plan.Target2 = nearestResistance + atr * 0.5m;
            plan.StopLoss = nearestSupport - atr * 0.5m;
            plan.RiskReward = "1:1.5 (range trades)";
            plan.AvoidList.Add("Trend trades in middle of range");
            plan.AvoidList.Add("Large position sizes in choppy market");
            plan.WatchList.Add($"Breakout above {nearestResistance:F0} = go BULLISH");
            plan.WatchList.Add($"Breakdown below {nearestSupport:F0} = go BEARISH");
        }

        // Cautions
        if (indicators.RSI.Signal == "overbought") plan.Cautions.Add("RSI overbought — pullback likely, don't chase");
        if (indicators.RSI.Signal == "oversold") plan.Cautions.Add("RSI oversold — bounce likely, don't short blindly");
        if (indicators.ADX.Signal == "weak") plan.Cautions.Add("ADX weak — avoid trend trades, use range strategies");
        if (trend.Alignment == "CONFLICTING") plan.Cautions.Add("Timeframes conflicting — reduce position size");

        var now = DateTime.UtcNow.AddHours(5.5); // IST
        if (now.DayOfWeek == DayOfWeek.Tuesday) plan.Cautions.Add("NIFTY EXPIRY DAY — reduce size after 1:30 PM");
        if (now.DayOfWeek == DayOfWeek.Thursday) plan.Cautions.Add("SENSEX EXPIRY DAY — reduce size after 1:30 PM");
        if (IsLastWednesdayOfMonth(now)) plan.Cautions.Add("BANKNIFTY MONTHLY EXPIRY — high volatility expected");

        return plan;
    }

    private static bool IsLastWednesdayOfMonth(DateTime date)
    {
        if (date.DayOfWeek != DayOfWeek.Wednesday) return false;
        var lastDay = new DateTime(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
        while (lastDay.DayOfWeek != DayOfWeek.Wednesday) lastDay = lastDay.AddDays(-1);
        return date.Date == lastDay.Date;
    }

    /// <summary>
    /// Detect candle pattern from OHLC values.
    /// Returns (PatternName, BullishOrBearish) e.g. ("Hammer", "BULLISH")
    /// </summary>
    private static (string Pattern, string Type) DetectCandlePattern(decimal open, decimal high, decimal low, decimal close)
    {
        var body = Math.Abs(close - open);
        var range = high - low;
        if (range == 0) return ("No Range", "NEUTRAL");

        var bodyRatio = body / range;
        var upperWick = high - Math.Max(open, close);
        var lowerWick = Math.Min(open, close) - low;
        var isBullish = close > open;
        var change = open > 0 ? (close - open) / open * 100 : 0;

        // Marubozu — almost all body, no wicks (>90% body + meaningful move)
        if (bodyRatio > 0.9m && Math.Abs(change) > 1.5m)
            return (isBullish ? "Bullish Marubozu" : "Bearish Marubozu", isBullish ? "BULLISH" : "BEARISH");

        // Doji — very small body (<10% of range)
        if (bodyRatio < 0.1m)
        {
            if (upperWick > range * 0.3m && lowerWick > range * 0.3m)
                return ("Long-Legged Doji", "NEUTRAL");
            if (upperWick > range * 0.6m)
                return ("Gravestone Doji", "BEARISH");
            if (lowerWick > range * 0.6m)
                return ("Dragonfly Doji", "BULLISH");
            return ("Doji", "NEUTRAL");
        }

        // Hammer / Hanging Man — small body at top, long lower wick (>2x body)
        if (bodyRatio < 0.35m && lowerWick > body * 2 && upperWick < body * 0.5m)
            return (isBullish ? "Bullish Hammer" : "Hanging Man", isBullish ? "BULLISH" : "BEARISH");

        // Inverted Hammer / Shooting Star — small body at bottom, long upper wick
        if (bodyRatio < 0.35m && upperWick > body * 2 && lowerWick < body * 0.5m)
            return (isBullish ? "Inverted Hammer" : "Shooting Star", isBullish ? "BULLISH" : "BEARISH");

        // Spinning Top — small body with wicks on both sides
        if (bodyRatio < 0.3m && upperWick > body && lowerWick > body)
            return ("Spinning Top", "NEUTRAL");

        // Strong candle (>70% body, meaningful move)
        if (bodyRatio > 0.7m && Math.Abs(change) > 0.8m)
            return (isBullish ? "Strong Bullish" : "Strong Bearish", isBullish ? "BULLISH" : "BEARISH");

        // Regular candle
        if (bodyRatio > 0.5m)
            return (isBullish ? "Bullish" : "Bearish", isBullish ? "BULLISH" : "BEARISH");

        // Small body with some wicks
        return (Math.Abs(change) < 0.2m ? "Indecision" : (isBullish ? "Mild Bullish" : "Mild Bearish"),
                Math.Abs(change) < 0.2m ? "NEUTRAL" : (isBullish ? "BULLISH" : "BEARISH"));
    }
}
