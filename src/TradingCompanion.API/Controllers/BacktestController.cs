using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Core.Backtesting;
using TradingCompanion.Core.Engine;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for backtesting operations.
/// Run backtests against historical data to validate setup performance.
/// </summary>
[Route("api/[controller]")]
public class BacktestController : BaseApiController
{
    private readonly BacktestEngine _backtestEngine;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<BacktestController> _logger;
    private readonly SimpleSignalEngine _simpleEngine;
    private readonly ITechnicalIndicatorService _indicatorService;

    public BacktestController(
        BacktestEngine backtestEngine,
        IUnitOfWork unitOfWork,
        ILogger<BacktestController> logger,
        SimpleSignalEngine simpleEngine,
        ITechnicalIndicatorService indicatorService)
    {
        _backtestEngine = backtestEngine;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _simpleEngine = simpleEngine;
        _indicatorService = indicatorService;
    }

    /// <summary>
    /// Run a backtest for a symbol over a date range.
    /// Uses 15-min candles from the database.
    /// 
    /// Example: POST /api/backtest/run
    /// Body: { "symbol": "NIFTY", "daysBack": 180 }
    /// </summary>
    [HttpPost("run")]
    public async Task<IActionResult> RunBacktest([FromBody] RunBacktestRequest request)
    {
        var symbol = request.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request.DaysBack > 0 ? request.DaysBack : 180;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        _logger.LogInformation("Backtest requested: {Symbol} for last {Days} days", symbol, daysBack);

        // Load 15-min candles from database
        var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        if (candles15Min.Count < 100)
        {
            return Ok(new { Error = $"Not enough 15-min candles for {symbol}. Found: {candles15Min.Count}. Need at least 100." });
        }

        // Load daily candles for indicator calculation
        var dailyCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.Daily, startDate.AddDays(-60), endDate);

        // Run backtest
        var result = await _backtestEngine.RunAsync(symbol, candles15Min, dailyCandles, startDate, endDate);

        return Ok(result);
    }

    /// <summary>
    /// Run backtest for all symbols and return comparative results.
    /// </summary>
    [HttpPost("run-all")]
    public async Task<IActionResult> RunBacktestAll([FromBody] RunBacktestRequest? request = null)
    {
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 180;
        var symbols = new[] { "NIFTY", "BANKNIFTY", "SENSEX" };
        var results = new List<BacktestResult>();

        foreach (var symbol in symbols)
        {
            var endDate = DateTime.Now;
            var startDate = endDate.AddDays(-daysBack);

            var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
                symbol, TimeFrame.FifteenMinute, startDate, endDate);

            var dailyCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
                symbol, TimeFrame.Daily, startDate.AddDays(-60), endDate);

            if (candles15Min.Count >= 100)
            {
                var result = await _backtestEngine.RunAsync(symbol, candles15Min, dailyCandles, startDate, endDate);
                results.Add(result);
            }
        }

        return Ok(results);
    }
    /// <summary>
    /// Analyze historical data for Volatility Squeeze Breakout (scalp) patterns.
    /// Finds instances where market consolidated then exploded.
    /// Returns: win rate, best time of day, avg move size.
    /// 
    /// POST /api/backtest/analyze-scalp
    /// Body: { "symbol": "NIFTY", "daysBack": 365 }
    /// </summary>
    [HttpPost("analyze-scalp")]
    public async Task<IActionResult> AnalyzeScalpPattern([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 365;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        var candles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        if (candles.Count < 100)
            return Ok(new { Error = $"Not enough data. Found: {candles.Count} candles" });

        var analyzer = new TradingCompanion.Core.Backtesting.ScalpPatternAnalyzer(
            HttpContext.RequestServices.GetRequiredService<Domain.Interfaces.Services.ITechnicalIndicatorService>());

        var result = analyzer.AnalyzeSqueezeBreakouts(symbol, candles);

        return Ok(result);
    }

    /// <summary>
    /// Backtest the SIMPLE Signal Engine (legacy — ORB + Range Breakout).
    /// Kept for comparison against SpecSignalEngine results.
    /// 
    /// POST /api/backtest/simple
    /// Body: { "symbol": "NIFTY", "daysBack": 30 }
    /// </summary>
    [HttpPost("simple")]
    public async Task<IActionResult> RunSimpleBacktest([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 30;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        var candles5Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FiveMinute, startDate, endDate);
        var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);

        if (candles5Min.Count < 20 && candles15Min.Count < 20)
        {
            return Ok(new { Error = $"Not enough candles. 5-min: {candles5Min.Count}, 15-min: {candles15Min.Count}" });
        }

        // Dual timeframe: 5-min for morning (9:30-10:30), 15-min after 10:30
        // Matches live behavior: signals trigger on 5-min close in morning, 15-min close after
        var morningCutoff = new TimeSpan(10, 30, 0);
        var allCandles = new List<Candle>();

        foreach (var c in candles5Min.Where(c => c.Timestamp.TimeOfDay < morningCutoff))
            allCandles.Add(c);
        foreach (var c in candles15Min.Where(c => c.Timestamp.TimeOfDay >= morningCutoff))
            allCandles.Add(c);

        var candles = allCandles.OrderBy(c => c.Timestamp).ToList();
        var timeframe = "5-min (morning) + 15-min (session)";

        // Reset engine trackers before backtest (isolated from live tracker)
        _simpleEngine.ResetTrackers();

        var signals = new List<object>();
        var wins = 0;
        var losses = 0;
        var totalProfit = 0m;
        var totalLoss = 0m;
        var tradesPerDay = new Dictionary<string, int>();
        var setupBreakdown = new Dictionary<string, (int wins, int losses, decimal pnl)>();

        for (int i = 10; i < candles.Count; i++)
        {
            var lookback = candles.Skip(Math.Max(0, i - 20)).Take(21).ToList();
            if (lookback.Count < 10) continue;

            var currentPrice = lookback.Last().Close;
            var signal = _simpleEngine.Evaluate(symbol, lookback, dailyData!, currentPrice);

            if (signal == null) continue;

            var dayKey = signal.Time.ToString("yyyy-MM-dd");
            if (!tradesPerDay.ContainsKey(dayKey)) tradesPerDay[dayKey] = 0;
            tradesPerDay[dayKey]++;

            // Simulate: check next 8 candles for SL or T1 hit
            var hit = "OPEN";
            var exitPrice = signal.Entry;
            var profitPts = 0m;

            for (int j = i + 1; j < Math.Min(i + 9, candles.Count); j++)
            {
                var next = candles[j];

                if (signal.Direction == SignalType.BuyCall)
                {
                    if (next.Low <= signal.StopLoss) { hit = "SL"; exitPrice = signal.StopLoss; break; }
                    if (next.High >= signal.Target1) { hit = "T1"; exitPrice = signal.Target1; break; }
                }
                else
                {
                    if (next.High >= signal.StopLoss) { hit = "SL"; exitPrice = signal.StopLoss; break; }
                    if (next.Low <= signal.Target1) { hit = "T1"; exitPrice = signal.Target1; break; }
                }
            }

            if (hit == "OPEN")
            {
                hit = "EXPIRED";
                exitPrice = candles[Math.Min(i + 8, candles.Count - 1)].Close;
            }

            profitPts = signal.Direction == SignalType.BuyCall
                ? exitPrice - signal.Entry
                : signal.Entry - exitPrice;

            if (profitPts > 0) { wins++; totalProfit += profitPts; }
            else { losses++; totalLoss += Math.Abs(profitPts); }

            // Per-setup breakdown
            var setupCat = signal.Setup.Contains("ORB") ? "ORB" : "Range Breakout";
            if (!setupBreakdown.ContainsKey(setupCat)) setupBreakdown[setupCat] = (0, 0, 0m);
            var (sw, sl2, sp) = setupBreakdown[setupCat];
            setupBreakdown[setupCat] = profitPts > 0 ? (sw + 1, sl2, sp + profitPts) : (sw, sl2 + 1, sp - Math.Abs(profitPts));

            signals.Add(new
            {
                signal.Time,
                signal.Setup,
                Direction = signal.Direction.ToString(),
                signal.Entry,
                signal.StopLoss,
                signal.Target1,
                signal.Target2,
                signal.Confidence,
                signal.Grade,
                signal.WithTrend,
                signal.RiskReward,
                signal.Reason,
                Exit = exitPrice,
                ProfitPts = Math.Round(profitPts, 2),
                Result = hit
            });

            i += 4; // Skip ahead (give trade room)
        }

        var netPts = totalProfit - totalLoss;
        var winRate = (wins + losses) > 0 ? (decimal)wins / (wins + losses) * 100 : 0;

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} days",
            Timeframe = timeframe,
            TotalCandles = candles.Count,
            TotalSignals = signals.Count,
            Wins = wins,
            Losses = losses,
            WinRate = Math.Round(winRate, 1),
            TotalProfit = Math.Round(totalProfit, 2),
            TotalLoss = Math.Round(totalLoss, 2),
            NetPnL = Math.Round(netPts, 2),
            ProfitFactor = totalLoss > 0 ? Math.Round(totalProfit / totalLoss, 2) : 0,
            AvgWin = wins > 0 ? Math.Round(totalProfit / wins, 2) : 0,
            AvgLoss = losses > 0 ? Math.Round(totalLoss / losses, 2) : 0,
            TradingDays = tradesPerDay.Count,
            AvgTradesPerDay = tradesPerDay.Count > 0 ? Math.Round((decimal)signals.Count / tradesPerDay.Count, 1) : 0,
            SetupBreakdown = setupBreakdown.Select(kv => new
            {
                Setup = kv.Key,
                Wins = kv.Value.wins,
                Losses = kv.Value.losses,
                WinRate = (kv.Value.wins + kv.Value.losses) > 0
                    ? Math.Round((decimal)kv.Value.wins / (kv.Value.wins + kv.Value.losses) * 100, 1) : 0,
                NetPnL = Math.Round(kv.Value.pnl, 2)
            }),
            Signals = signals
        });
    }
    /// <summary>
    /// Backtest the PreMoveAlert Engine on historical data.
    /// Shows when alerts would have fired and what happened AFTER.
    /// Cross-check on TradingView to verify.
    /// 
    /// POST /api/backtest/premove
    /// Body: { "symbol": "NIFTY", "daysBack": 10 }
    /// </summary>
    [HttpPost("premove")]
    public async Task<IActionResult> RunPreMoveBacktest([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 10;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        var candles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);

        if (candles.Count < 30)
            return Ok(new { Error = $"Not enough candles. Found: {candles.Count}" });

        var preMoveEngine = HttpContext.RequestServices.GetRequiredService<PreMoveAlertEngine>();

        var alerts = new List<object>();
        var context = new MarketContext
        {
            Symbol = symbol,
            ATR = dailyData?.ATR14 ?? 250,
            ADX = dailyData?.ADX14 ?? 15,
            VIX = 15
        };

        // Walk through candles with 20-candle lookback
        for (int i = 20; i < candles.Count; i++)
        {
            var lookback = candles.Skip(i - 20).Take(21).ToList();
            if (lookback.Count < 20) continue;

            var alert = preMoveEngine.Analyze(symbol, lookback, dailyData!, context);

            if (alert.Score >= 40) // Only record WARM+ alerts
            {
                // Check what happened in next 6 candles (90 min on 15-min TF)
                var priceAtAlert = lookback.Last().Close;
                var maxUp = 0m;
                var maxDown = 0m;
                var moveDirection = "NONE";
                var moveSize = 0m;

                for (int j = i + 1; j < Math.Min(i + 7, candles.Count); j++)
                {
                    var future = candles[j];
                    var upMove = future.High - priceAtAlert;
                    var downMove = priceAtAlert - future.Low;
                    if (upMove > maxUp) maxUp = upMove;
                    if (downMove > maxDown) maxDown = downMove;
                }

                if (maxUp > maxDown && maxUp > 30)
                {
                    moveDirection = "BULLISH";
                    moveSize = maxUp;
                }
                else if (maxDown > maxUp && maxDown > 30)
                {
                    moveDirection = "BEARISH";
                    moveSize = maxDown;
                }

                var predicted = alert.DirectionHint?.Contains("BULLISH") == true ? "BULLISH"
                    : alert.DirectionHint?.Contains("BEARISH") == true ? "BEARISH" : "UNCLEAR";

                var correct = (predicted == moveDirection) ||
                              (moveDirection == "NONE"); // No big move = can't be wrong

                alerts.Add(new
                {
                    Time = lookback.Last().Timestamp,
                    TimeIST = lookback.Last().Timestamp.AddHours(5.5).ToString("dd-MMM HH:mm"),
                    alert.Score,
                    Level = alert.Level.ToString(),
                    PredictedDirection = predicted,
                    Signals = alert.Signals,
                    PriceAtAlert = priceAtAlert,
                    // What actually happened after
                    ActualDirection = moveDirection,
                    ActualMoveSize = Math.Round(moveSize, 1),
                    MaxUp = Math.Round(maxUp, 1),
                    MaxDown = Math.Round(maxDown, 1),
                    DirectionCorrect = correct,
                    alert.ExpectedIn
                });

                // Skip ahead to avoid duplicate alerts for same compression
                i += 3;
            }
        }

        // Calculate accuracy
        var totalAlerts = alerts.Count;
        var alertsWithMove = alerts.Count(a => ((dynamic)a).ActualDirection != "NONE");
        var correctDirection = alerts.Count(a => ((dynamic)a).DirectionCorrect == true);
        var hitRate = totalAlerts > 0 ? Math.Round((decimal)alertsWithMove / totalAlerts * 100, 1) : 0;
        var dirAccuracy = alertsWithMove > 0 ? Math.Round((decimal)correctDirection / alertsWithMove * 100, 1) : 0;

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} days",
            TotalCandles = candles.Count,
            TotalAlerts = totalAlerts,
            AlertsFollowedByBigMove = alertsWithMove,
            HitRate = hitRate, // % of alerts that had a 30+ pt move after
            DirectionAccuracy = dirAccuracy, // % of time predicted direction was correct
            Alerts = alerts
        });
    }

    /// <summary>
    /// Backtest Compression Detection (Stage 5A) — shows when compression was detected
    /// and what happened after (breakout direction + size).
    /// POST /api/backtest/compression
    /// </summary>
    [HttpPost("compression")]
    public async Task<IActionResult> RunCompressionBacktest([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 20;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        var candles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FiveMinute, startDate, endDate);

        if (candles.Count < 30)
            return Ok(new { Error = $"Not enough candles. Found: {candles.Count}" });

        var compressionEngine = HttpContext.RequestServices.GetRequiredService<CompressionDetectionEngine>();

        var detections = new List<object>();
        var totalArmed = 0;
        var breakoutsFollowed = 0;

        for (int i = 24; i < candles.Count - 6; i++)
        {
            var lookback = candles.Skip(i - 24).Take(25).ToList();
            var state = compressionEngine.Detect(symbol, lookback);

            if (!state.IsArmed) continue;
            totalArmed++;

            // Check what happened in next 6 candles
            var priceAtDetection = lookback.Last().Close;
            var maxUp = 0m;
            var maxDown = 0m;

            for (int j = i + 1; j < Math.Min(i + 7, candles.Count); j++)
            {
                var fut = candles[j];
                if (fut.High - priceAtDetection > maxUp) maxUp = fut.High - priceAtDetection;
                if (priceAtDetection - fut.Low > maxDown) maxDown = priceAtDetection - fut.Low;
            }

            var actualDirection = maxUp > maxDown ? "UP" : "DOWN";
            var actualMove = Math.Max(maxUp, maxDown);
            if (actualMove > state.RangeWidth) breakoutsFollowed++;

            detections.Add(new
            {
                Time = lookback.Last().Timestamp,
                TimeIST = lookback.Last().Timestamp.AddHours(5.5).ToString("dd-MMM HH:mm"),
                RangeHigh = Math.Round(state.RangeHigh, 0),
                RangeLow = Math.Round(state.RangeLow, 0),
                RangeWidth = Math.Round(state.RangeWidth, 0),
                state.AtrContraction,
                state.TouchesHigh,
                state.TouchesLow,
                state.VolumeDeclining,
                ActualDirection = actualDirection,
                ActualMove = Math.Round(actualMove, 0),
                MoveExceededRange = actualMove > state.RangeWidth,
                PriceAtDetection = Math.Round(priceAtDetection, 0)
            });

            i += 5; // Skip ahead
        }

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} days",
            TotalCandles = candles.Count,
            CompressionsDetected = totalArmed,
            BreakoutsFollowed = breakoutsFollowed,
            HitRate = totalArmed > 0 ? Math.Round((decimal)breakoutsFollowed / totalArmed * 100, 1) : 0,
            Detections = detections
        });
    }

    /// <summary>
    /// Backtest Day Classification — shows what each day would have been classified as.
    /// Cross-check against actual market behavior on TradingView.
    /// 
    /// POST /api/backtest/day-classification
    /// Body: { "symbol": "NIFTY", "daysBack": 20 }
    /// </summary>
    [HttpPost("day-classification")]
    public async Task<IActionResult> RunDayClassificationBacktest([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 20;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        // Get 5-min candles for the period
        var allCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FiveMinute, startDate, endDate);

        var dailyData = await _unitOfWork.DailyDataRepository.GetLatestAsync(symbol);

        if (allCandles.Count < 50)
            return Ok(new { Error = $"Not enough candles. Found: {allCandles.Count}" });

        var dayClassEngine = HttpContext.RequestServices.GetRequiredService<DayClassificationEngine>();
        var expiryService = HttpContext.RequestServices.GetRequiredService<
            TradingCompanion.Infrastructure.External.AngelOne.ExpiryService>();

        // Get VIX from cache or DB
        var cacheService = HttpContext.RequestServices.GetRequiredService<IRedisCacheService>();
        var vix = await cacheService.GetVIXAsync() ?? 14m;

        var results = new List<object>();

        // Group candles by date and classify each day
        var dayGroups = allCandles
            .GroupBy(c => c.Timestamp.Date)
            .Where(g => g.Count() >= 6) // Need at least 30 min of data
            .OrderBy(g => g.Key);

        // Historical candles for average calculation (all candles before current day)
        foreach (var dayGroup in dayGroups)
        {
            var date = dayGroup.Key;
            var dayCandles = dayGroup.OrderBy(c => c.Timestamp).ToList();

            // Historical = all candles before this date (for 20-day averages)
            var historicalCandles = allCandles
                .Where(c => c.Timestamp.Date < date)
                .OrderBy(c => c.Timestamp)
                .ToList();

            if (historicalCandles.Count < 20) continue; // Need history for averages

            var isExpiry = expiryService.IsExpiryDay(symbol);

            var classification = dayClassEngine.Classify(
                symbol, dayCandles, historicalCandles, dailyData!, vix, vix * 0.97m, isExpiry);

            // Calculate actual day range for comparison
            var actualRange = dayCandles.Max(c => c.High) - dayCandles.Min(c => c.Low);
            var actualDirection = dayCandles.Last().Close > dayCandles.First().Open ? "UP" : "DOWN";
            var actualMove = dayCandles.Last().Close - dayCandles.First().Open;

            results.Add(new
            {
                Date = date.ToString("dd-MMM (ddd)"),
                classification.DayType,
                classification.Confidence,
                Conditions = classification.Conditions,
                ActualRange = Math.Round(actualRange, 0),
                ActualDirection = actualDirection,
                ActualMove = Math.Round(actualMove, 0),
                AllowsBreakout = classification.AllowsBreakoutSetups,
                AllowsCompression = classification.AllowsCompressionSetups,
                ReduceSize = classification.ReduceSize
            });
        }

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} days",
            TotalDays = results.Count,
            DayTypeSummary = new
            {
                TrendDays = results.Count(r => ((dynamic)r).DayType.ToString() == "TrendDay"),
                RangeDays = results.Count(r => ((dynamic)r).DayType.ToString() == "RangeDay"),
                VolatileEventDays = results.Count(r => ((dynamic)r).DayType.ToString() == "VolatileEventDay"),
                LowVolDays = results.Count(r => ((dynamic)r).DayType.ToString() == "LowVolatilityDay")
            },
            Days = results
        });
    }

    /// <summary>
    /// Stage 16: Run held-out period validation.
    /// Splits data into train (first 60 days) and test (last 30 days).
    /// Reports per-setup metrics, transaction costs, and overfitting detection.
    /// 
    /// POST /api/backtest/validate
    /// Body: { "symbol": "NIFTY", "daysBack": 90 }
    /// </summary>
    [HttpPost("validate")]
    public async Task<IActionResult> RunValidation([FromBody] RunBacktestRequest? request = null)
    {
        var symbol = request?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = request?.DaysBack > 0 ? request.DaysBack : 90;

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        _logger.LogInformation("Stage 16 Validation: {Symbol} for last {Days} days", symbol, daysBack);

        // Load candles
        var candles15Min = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FifteenMinute, startDate, endDate);

        if (candles15Min.Count < 200)
        {
            return Ok(new { Error = $"Not enough candles for validation. Found: {candles15Min.Count}. Need 200+." });
        }

        var dailyCandles = await _unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.Daily, startDate.AddDays(-60), endDate);

        // Create validation engine
        var validationEngine = new BacktestValidationEngine(
            _backtestEngine,
            HttpContext.RequestServices.GetRequiredService<ILogger<BacktestValidationEngine>>());

        var result = await validationEngine.ValidateAsync(
            symbol, candles15Min, dailyCandles, startDate, endDate);

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} days",
            result.TrainDays,
            result.TestDays,
            result.IsOverfit,
            result.OverfitReason,
            TrainPeriod = new
            {
                Start = result.TrainPeriodStart.ToString("yyyy-MM-dd"),
                End = result.TrainPeriodEnd.ToString("yyyy-MM-dd"),
                TotalTrades = result.TrainResult.TotalTrades,
                WinRate = Math.Round(result.TrainResult.WinRate, 1),
                NetProfit = Math.Round(result.TrainResult.NetProfitAfterCosts, 1),
                ProfitFactor = Math.Round(result.TrainResult.ProfitFactor, 2),
                MaxDrawdown = Math.Round(result.TrainResult.MaxDrawdown, 1),
                TransactionCosts = Math.Round(result.TrainResult.TotalTransactionCosts, 1),
                Expectancy = Math.Round(result.ExpectancyTrain, 1)
            },
            TestPeriod = new
            {
                Start = result.TestPeriodStart.ToString("yyyy-MM-dd"),
                End = result.TestPeriodEnd.ToString("yyyy-MM-dd"),
                TotalTrades = result.TestResult.TotalTrades,
                WinRate = Math.Round(result.TestResult.WinRate, 1),
                NetProfit = Math.Round(result.TestResult.NetProfitAfterCosts, 1),
                ProfitFactor = Math.Round(result.TestResult.ProfitFactor, 2),
                MaxDrawdown = Math.Round(result.TestResult.MaxDrawdown, 1),
                TransactionCosts = Math.Round(result.TestResult.TotalTransactionCosts, 1),
                Expectancy = Math.Round(result.ExpectancyTest, 1)
            },
            Comparison = new
            {
                WinRateDelta = Math.Round(result.WinRateDelta, 1),
                ProfitFactorDelta = Math.Round(result.ProfitFactorDelta, 2),
                ExpectancyDelta = Math.Round(result.ExpectancyTest - result.ExpectancyTrain, 1)
            },
            SetupComparisons = result.SetupComparisons.Select(c => new
            {
                c.SetupName,
                Train = new { Trades = c.TrainTrades, WinRate = Math.Round(c.TrainWinRate, 1), AvgProfit = Math.Round(c.TrainAvgProfit, 1) },
                Test = new { Trades = c.TestTrades, WinRate = Math.Round(c.TestWinRate, 1), AvgProfit = Math.Round(c.TestAvgProfit, 1) },
                WinRateDelta = Math.Round(c.WinRateDelta, 1),
                c.IsOverfit
            })
        });
    }
}

/// <summary>
/// Request model for running a backtest.
/// </summary>
public class RunBacktestRequest
{
    public string? Symbol { get; set; } = "NIFTY";
    public int DaysBack { get; set; } = 180;
}
