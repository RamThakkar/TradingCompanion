using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Core.Engine;
using TradingCompanion.Core.Engine.MarketStructure;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Diagnostic API — test dashboard with dummy data outside market hours.
/// Call these endpoints to verify index.html displays everything correctly.
/// 
/// Usage:
///   POST https://sanra.click/api/diagnostic/simulate-engine-state
///   POST https://sanra.click/api/diagnostic/simulate-signal
///   POST https://sanra.click/api/diagnostic/simulate-tick
/// 
/// REMOVE or protect this controller before going to production multi-user.
/// </summary>
[Route("api/[controller]")]
[ApiController]
public class DiagnosticController : ControllerBase
{
    private readonly IEventBroadcaster _broadcaster;
    private readonly IRedisCacheService _cacheService;
    private readonly SignalTrackerService _trackerService;
    private readonly IServiceProvider _serviceProvider;

    public DiagnosticController(
        IEventBroadcaster broadcaster,
        IRedisCacheService cacheService,
        SignalTrackerService trackerService,
        IServiceProvider serviceProvider)
    {
        _broadcaster = broadcaster;
        _cacheService = cacheService;
        _trackerService = trackerService;
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// Simulate a full engine state broadcast to test the Engine State Bar.
    /// Sends: Day Type, Compression, Active Setups, Status, Indicators.
    /// </summary>
    [HttpPost("simulate-engine-state")]
    public async Task<IActionResult> SimulateEngineState([FromBody] SimulateStateRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var dayType = req?.DayType ?? "TrendDay";
        var isCompressed = req?.IsCompressed ?? false;
        var isArmed = req?.IsArmed ?? false;

        await _broadcaster.BroadcastMarketContextAsync(new
        {
            Symbol = symbol,
            DailyBias = "bullish",
            HourlyStructure = "bullish",
            Min15Bias = "bullish",
            Min5Bias = "neutral",
            ADX = 24m,
            ATR = 38.5m,   // Intraday 5-min ATR
            RSI = 55m,
            EMA20 = 24100m,
            VWAP = 24050m,
            VIX = 13.5m,
            DayType = dayType,
            DayConfidence = 75,
            IsCompressed = isCompressed,
            IsArmed = isArmed,
            CompressionRangeHigh = isCompressed ? 24120m : 0m,
            CompressionRangeLow = isCompressed ? 24080m : 0m,
            CompressionScore = isArmed ? 100 : isCompressed ? 70 : 0,
            SignalsToday = req?.SignalsToday ?? 0,
            SetupORBActive = dayType == "TrendDay" || dayType == "VolatileEventDay",
            SetupCompressionActive = true,
            IsORBDisabled = false,
            IsCompressionDisabled = false,
            IsCooldown = req?.IsCooldown ?? false
        });

        return Ok(new { Message = $"Engine state broadcast: {dayType}, Compressed={isCompressed}, Armed={isArmed}" });
    }

    /// <summary>
    /// Simulate a signal to test the signal card rendering.
    /// </summary>
    [HttpPost("simulate-signal")]
    public async Task<IActionResult> SimulateSignal([FromBody] SimulateSignalRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var setup = req?.Setup ?? "Compression Breakout";
        var isBuyCall = req?.IsBuyCall ?? true;

        var signal = new Domain.Models.SignalResult
        {
            Symbol = symbol,
            SignalType = isBuyCall ? SignalType.BuyCall : SignalType.BuyPut,
            Setup = SetupType.Setup8_LunchBreakRange,
            SetupName = setup,
            EntryPrice = 24100m,
            StopLoss = 24060m,
            Target1 = 24160m,
            Target2 = 24220m,
            RiskRewardRatio = 2.5m,
            ConfidenceScore = 82,
            ProbabilityScore = 78,
            Reason = $"[SPEC] {setup} — test signal",
            GeneratedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            IsRecommended = true,
            Rank = 1,
            MarketContext = $"Day: TrendDay | R:R 2.5 | Vol ✓ | With trend"
        };

        await _broadcaster.BroadcastSignalAsync(symbol, signal);

        return Ok(new { Message = $"Signal broadcast: {setup} {(isBuyCall ? "BUY CALL" : "BUY PUT")} @ 24100" });
    }

    /// <summary>
    /// Simulate a tick update to test price display + change values.
    /// </summary>
    [HttpPost("simulate-tick")]
    public async Task<IActionResult> SimulateTick([FromBody] SimulateTickRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var price = req?.Price ?? 24100m;
        var change = req?.Change ?? 55.25m;
        var pct = req?.ChangePercent ?? 0.23m;

        await _broadcaster.BroadcastTickAsync(symbol, new
        {
            Symbol = symbol,
            Price = price,
            Change = change,
            ChangePercent = pct,
            Volume = 125000m,
            Timestamp = DateTime.Now
        });

        return Ok(new { Message = $"Tick broadcast: {symbol} @ {price} ({change:+0.00;-0.00} / {pct:+0.00;-0.00}%)" });
    }

    /// <summary>
    /// Simulate Movement Radar (compression state) to test the radar card.
    /// </summary>
    [HttpPost("simulate-radar")]
    public async Task<IActionResult> SimulateRadar([FromBody] SimulateRadarRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var score = req?.Score ?? 65;
        var level = req?.Level ?? "Hot";

        await _broadcaster.BroadcastPreMoveAlertAsync(new
        {
            Symbol = symbol,
            Score = score,
            Level = level,
            Signals = new[] { "ATR contracting: 0.58", "Touches: 3H / 2L", "Volume declining" },
            DirectionHint = "Likely BULLISH (price above EMA)",
            ExpectedIn = "2-4 candles",
            ShouldAlert = score >= 40,
            RangeHigh = 24120m,
            RangeLow = 24080m,
            Timestamp = DateTime.UtcNow
        });

        return Ok(new { Message = $"Radar broadcast: Score={score}, Level={level}" });
    }

    /// <summary>
    /// Full test: Broadcasts tick + engine state + radar all at once.
    /// One-click test for the entire dashboard.
    /// </summary>
    [HttpPost("test-all")]
    public async Task<IActionResult> TestAll()
    {
        // Tick
        await _broadcaster.BroadcastTickAsync("NIFTY", new
        {
            Symbol = "NIFTY", Price = 24150.50m, Change = 72.30m,
            ChangePercent = 0.30m, Volume = 180000m, Timestamp = DateTime.Now
        });

        // Engine state
        await _broadcaster.BroadcastMarketContextAsync(new
        {
            Symbol = "NIFTY", DailyBias = "bullish", HourlyStructure = "bullish",
            Min15Bias = "bullish", Min5Bias = "neutral",
            ADX = 26m, ATR = 42.3m, RSI = 58m, EMA20 = 24080m, VWAP = 24020m, VIX = 14.2m,
            DayType = "TrendDay", DayConfidence = 80,
            IsCompressed = true, IsArmed = false,
            CompressionRangeHigh = 24180m, CompressionRangeLow = 24120m,
            CompressionScore = 70, SignalsToday = 1,
            SetupORBActive = true, SetupCompressionActive = true,
            IsORBDisabled = false, IsCompressionDisabled = false, IsCooldown = false
        });

        // Radar
        await _broadcaster.BroadcastPreMoveAlertAsync(new
        {
            Symbol = "NIFTY", Score = 55, Level = "Warm",
            Signals = new[] { "Compressing: 60pts range", "ATR ratio: 0.61" },
            DirectionHint = "Likely BULLISH (price above EMA)",
            ExpectedIn = "2-6 candles", ShouldAlert = true,
            RangeHigh = 24180m, RangeLow = 24120m, Timestamp = DateTime.UtcNow
        });

        return Ok(new
        {
            Message = "Full dashboard test broadcast sent",
            Check = "Open https://sanra.click and verify: Price=24150.50, Change=+72.30 (+0.30%), Day=Trend, Compression=Compressing, ATR=42.3, Radar=WARM(55)"
        });
    }

    /// <summary>
    /// Backtest SpecEngine on today's 5-min candles.
    /// Replays each candle close through the engine and reports what signals WOULD have fired.
    /// 
    /// POST /api/diagnostic/backtest-today
    /// Body: { "symbol": "NIFTY", "daysBack": 1 }
    /// </summary>
    [HttpPost("backtest-today")]
    public async Task<IActionResult> BacktestToday([FromBody] BacktestTodayRequest? req = null)
    {
        var symbol = req?.Symbol?.ToUpper() ?? "NIFTY";
        var daysBack = req?.DaysBack > 0 ? req.DaysBack : 1;

        using var scope = _serviceProvider.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var indicatorService = scope.ServiceProvider.GetRequiredService<ITechnicalIndicatorService>();
        var compressionEngine = scope.ServiceProvider.GetRequiredService<CompressionDetectionEngine>();
        var dayClassEngine = scope.ServiceProvider.GetRequiredService<DayClassificationEngine>();

        var endDate = DateTime.Now;
        var startDate = endDate.AddDays(-daysBack);

        // Get 5-min candles
        var allCandles = await unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.FiveMinute, startDate, endDate);

        if (allCandles.Count < 10)
        {
            return Ok(new { Error = $"Not enough 5-min candles for {symbol}. Found: {allCandles.Count}. Need 10+." });
        }

        // Get 1-min candles for Momentum Burst backtest
        var allCandles1Min = await unitOfWork.CandleRepository.GetCandlesAsync(
            symbol, TimeFrame.OneMinute, startDate, endDate);

        // Get daily data
        var dailyData = await unitOfWork.DailyDataRepository.GetLatestAsync(symbol);
        if (dailyData == null)
        {
            return Ok(new { Error = "DailyData not available. Run DailyDataFetcherJob first." });
        }

        // Get VIX
        var vix = await _cacheService.GetVIXAsync() ?? 14m;

        // Create a fresh SpecEngine with isolated tracker (won't affect live)
        var testTracker = new SignalTrackerService();
        var srEngine = new Core.Engine.MarketStructure.SupportResistanceEngine();
        var retestEngine = new BreakoutRetestEngine(
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<BreakoutRetestEngine>>());
        var specEngine = new SpecSignalEngine(
            compressionEngine, dayClassEngine, indicatorService, testTracker, srEngine, retestEngine,
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<SpecSignalEngine>>());

        // Historical candles for day classification
        var historicalCandles = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
            symbol, TimeFrame.FiveMinute, 500);

        var results = new List<object>();
        var dayClassResult = (DayClassification?)null;
        var signalsFired = 0;
        
        // P&L tracking
        int targetHitCount = 0, slHitCount = 0, expiredWinCount = 0, expiredLossCount = 0;
        decimal totalPnLPoints = 0;
        var setupStats = new Dictionary<string, (int wins, int losses, decimal pnl)>();
        
        // Compression tracking
        int compressionCount = 0, compressionWins = 0, compressionLosses = 0;
        decimal compressionTotalPnl = 0;
        var trackedCompressions = new HashSet<string>();

        // Walk through candles chronologically (need 24+ for compression detection)
        // IMPORTANT: Candles stored in UTC, SpecEngine expects IST timestamps
        var candles = allCandles.OrderBy(c => c.Timestamp).ToList();

        // Convert to IST for SpecEngine (checks TimeOfDay for 9:20, 9:45, etc.)
        var candlesIST = candles.Select(c => new Candle
        {
            Id = c.Id, SymbolId = c.SymbolId, TimeFrame = c.TimeFrame,
            Timestamp = c.Timestamp.AddHours(5.5),
            Open = c.Open, High = c.High, Low = c.Low, Close = c.Close,
            Volume = c.Volume, CreatedAt = c.CreatedAt
        }).ToList();

        var historicalIST = historicalCandles.Select(c => new Candle
        {
            Id = c.Id, SymbolId = c.SymbolId, TimeFrame = c.TimeFrame,
            Timestamp = c.Timestamp.AddHours(5.5),
            Open = c.Open, High = c.High, Low = c.Low, Close = c.Close,
            Volume = c.Volume, CreatedAt = c.CreatedAt
        }).ToList();

        for (int i = 10; i < candlesIST.Count; i++)
        {
            var lookback = candlesIST.Take(i + 1).ToList();
            var currentCandle = candlesIST[i];
            var timeOfDay = currentCandle.Timestamp.TimeOfDay;

            // Skip outside market hours
            if (timeOfDay < new TimeSpan(9, 20, 0) || timeOfDay >= new TimeSpan(15, 15, 0))
                continue;

            var isExpiry = currentCandle.Timestamp.DayOfWeek == DayOfWeek.Tuesday; // NIFTY

            var signal = specEngine.Evaluate(
                symbol, lookback, historicalIST, dailyData, vix, vix * 0.97m, isExpiry);

            // Check day classification (captures each day's classification)
            var dayKey = $"{symbol}_{currentCandle.Timestamp:yyyy-MM-dd}";
            var dc = testTracker.DayClassifications.GetValueOrDefault(dayKey);
            if (dc != null && (dayClassResult == null || dc != dayClassResult))
            {
                dayClassResult = dc;
                results.Add(new
                {
                    Date = currentCandle.Timestamp.ToString("yyyy-MM-dd"),
                    Time = currentCandle.Timestamp.ToString("HH:mm"),
                    Event = "DAY_CLASSIFIED",
                    DayType = dc.DayType.ToString(),
                    Confidence = dc.Confidence,
                    Conditions = dc.Conditions
                });
            }

            // Check compression state
            var comp = testTracker.CompressionStates.GetValueOrDefault(symbol);
            
            // === COMPRESSION TRACKING: Log every time compression arms ===
            if (comp != null && comp.IsArmed)
            {
                var compKey = $"{currentCandle.Timestamp.Date:yyyy-MM-dd}_{comp.RangeHigh:F0}_{comp.RangeLow:F0}";
                if (!trackedCompressions.Contains(compKey))
                {
                    trackedCompressions.Add(compKey);
                    compressionCount++;
                    
                    // Simulate breakout: look at next candles for price breaking range
                    string compOutcome = "NO_BREAKOUT";
                    decimal compPnl = 0;
                    string compDirection = "";
                    string compBreakTime = "";
                    
                    for (int j = i + 1; j < candlesIST.Count; j++)
                    {
                        var fc = candlesIST[j];
                        if (fc.Timestamp.Date != currentCandle.Timestamp.Date || 
                            fc.Timestamp.TimeOfDay >= new TimeSpan(15, 15, 0))
                            break;
                        
                        // Breakout above
                        if (fc.Close > comp.RangeHigh && fc.BodyRatio >= 0.40m)
                        {
                            compDirection = "BuyCall";
                            var entry = fc.Close;
                            var slDist = Math.Min(entry - comp.RangeLow, 50m); // Cap SL at 50pts
                            var sl = entry - slDist;
                            var t1 = entry + Math.Max(comp.RangeWidth, slDist * 1.5m);
                            compBreakTime = fc.Timestamp.ToString("HH:mm");
                            
                            for (int k = j + 1; k < candlesIST.Count; k++)
                            {
                                var oc = candlesIST[k];
                                if (oc.Timestamp.Date != currentCandle.Timestamp.Date ||
                                    oc.Timestamp.TimeOfDay >= new TimeSpan(15, 15, 0))
                                {
                                    compPnl = candlesIST[k - 1].Close - entry;
                                    compOutcome = compPnl >= 0 ? "EXPIRED_WIN" : "EXPIRED_LOSS";
                                    break;
                                }
                                if (oc.Low <= sl) { compOutcome = "SL_HIT"; compPnl = sl - entry; break; }
                                if (oc.High >= t1) { compOutcome = "TARGET_HIT"; compPnl = t1 - entry; break; }
                            }
                            break;
                        }
                        // Breakout below
                        if (fc.Close < comp.RangeLow && fc.BodyRatio >= 0.40m)
                        {
                            compDirection = "BuyPut";
                            var entry = fc.Close;
                            var slDist = Math.Min(comp.RangeHigh - entry, 50m); // Cap SL at 50pts
                            var sl = entry + slDist;
                            var t1 = entry - Math.Max(comp.RangeWidth, slDist * 1.5m);
                            compBreakTime = fc.Timestamp.ToString("HH:mm");
                            
                            for (int k = j + 1; k < candlesIST.Count; k++)
                            {
                                var oc = candlesIST[k];
                                if (oc.Timestamp.Date != currentCandle.Timestamp.Date ||
                                    oc.Timestamp.TimeOfDay >= new TimeSpan(15, 15, 0))
                                {
                                    compPnl = entry - candlesIST[k - 1].Close;
                                    compOutcome = compPnl >= 0 ? "EXPIRED_WIN" : "EXPIRED_LOSS";
                                    break;
                                }
                                if (oc.High >= sl) { compOutcome = "SL_HIT"; compPnl = entry - sl; break; }
                                if (oc.Low <= t1) { compOutcome = "TARGET_HIT"; compPnl = entry - t1; break; }
                            }
                            break;
                        }
                    }
                    
                    bool compWin = compOutcome == "TARGET_HIT" || compOutcome == "EXPIRED_WIN";
                    if (compWin) compressionWins++;
                    else if (compOutcome != "NO_BREAKOUT") compressionLosses++;
                    compressionTotalPnl += compPnl;
                    
                    results.Add(new
                    {
                        Date = currentCandle.Timestamp.ToString("yyyy-MM-dd"),
                        Time = currentCandle.Timestamp.ToString("HH:mm"),
                        Event = "COMPRESSION_ARMED",
                        RangeHigh = Math.Round(comp.RangeHigh, 0),
                        RangeLow = Math.Round(comp.RangeLow, 0),
                        RangeWidth = Math.Round(comp.RangeWidth, 0),
                        Ratio = comp.AtrContraction,
                        TouchesHigh = comp.TouchesHigh,
                        TouchesLow = comp.TouchesLow,
                        BreakoutDirection = compDirection,
                        BreakoutTime = compBreakTime,
                        Outcome = compOutcome,
                        PnLPoints = Math.Round(compPnl, 1)
                    });
                }
            }

            if (signal != null)
            {
                signalsFired++;
                
                // === P&L TRACKING: Check if price hits Target1 or StopLoss first ===
                string outcome = "OPEN"; // Default if market closes before either hit
                decimal pnlPoints = 0;
                string hitTime = "";
                int candlesToHit = 0;
                
                // Look at subsequent candles on the SAME day
                for (int j = i + 1; j < candlesIST.Count; j++)
                {
                    var futureCandle = candlesIST[j];
                    // Stop at end of day (15:15 IST) or next day
                    if (futureCandle.Timestamp.Date != currentCandle.Timestamp.Date ||
                        futureCandle.Timestamp.TimeOfDay >= new TimeSpan(15, 15, 0))
                    {
                        // Auto-close at market end if neither hit
                        if (outcome == "OPEN")
                        {
                            var exitPrice = candlesIST[j - 1].Close;
                            pnlPoints = signal.Direction == Domain.Enums.SignalType.BuyCall
                                ? exitPrice - signal.Entry
                                : signal.Entry - exitPrice;
                            outcome = pnlPoints >= 0 ? "EXPIRED_WIN" : "EXPIRED_LOSS";
                            candlesToHit = j - i;
                        }
                        break;
                    }
                    
                    candlesToHit = j - i;
                    
                    if (signal.Direction == Domain.Enums.SignalType.BuyCall)
                    {
                        // BuyCall: High hits target, Low hits stoploss
                        if (futureCandle.Low <= signal.StopLoss)
                        {
                            outcome = "SL_HIT";
                            pnlPoints = signal.StopLoss - signal.Entry; // Negative
                            hitTime = futureCandle.Timestamp.ToString("HH:mm");
                            break;
                        }
                        if (futureCandle.High >= signal.Target1)
                        {
                            outcome = "TARGET_HIT";
                            pnlPoints = signal.Target1 - signal.Entry; // Positive
                            hitTime = futureCandle.Timestamp.ToString("HH:mm");
                            break;
                        }
                    }
                    else // BuyPut
                    {
                        // BuyPut: Low hits target, High hits stoploss
                        if (futureCandle.High >= signal.StopLoss)
                        {
                            outcome = "SL_HIT";
                            pnlPoints = signal.Entry - signal.StopLoss; // Negative
                            hitTime = futureCandle.Timestamp.ToString("HH:mm");
                            break;
                        }
                        if (futureCandle.Low <= signal.Target1)
                        {
                            outcome = "TARGET_HIT";
                            pnlPoints = signal.Entry - signal.Target1; // Positive
                            hitTime = futureCandle.Timestamp.ToString("HH:mm");
                            break;
                        }
                    }
                }
                
                results.Add(new
                {
                    Time = currentCandle.Timestamp.ToString("HH:mm"),
                    Event = "SIGNAL",
                    signal.Setup,
                    Direction = signal.Direction.ToString(),
                    Entry = Math.Round(signal.Entry, 1),
                    StopLoss = Math.Round(signal.StopLoss, 1),
                    Target1 = Math.Round(signal.Target1, 1),
                    RiskReward = signal.RiskReward,
                    signal.Grade,
                    signal.VolumeConfirmed,
                    signal.WithTrend,
                    DayType = signal.DayType,
                    signal.Reason,
                    Outcome = outcome,
                    PnLPoints = Math.Round(pnlPoints, 1),
                    HitTime = hitTime,
                    CandlesToHit = candlesToHit
                });
                
                // Update P&L counters
                totalPnLPoints += pnlPoints;
                bool isWin = outcome == "TARGET_HIT" || outcome == "EXPIRED_WIN";
                if (outcome == "TARGET_HIT") targetHitCount++;
                else if (outcome == "SL_HIT") slHitCount++;
                else if (outcome == "EXPIRED_WIN") expiredWinCount++;
                else if (outcome == "EXPIRED_LOSS") expiredLossCount++;
                
                if (!setupStats.ContainsKey(signal.Setup))
                    setupStats[signal.Setup] = (0, 0, 0);
                var s = setupStats[signal.Setup];
                setupStats[signal.Setup] = isWin 
                    ? (s.wins + 1, s.losses, s.pnl + pnlPoints)
                    : (s.wins, s.losses + 1, s.pnl + pnlPoints);
            }
        }

        // === MOMENTUM BURST BACKTEST (1-min candles) ===
        var burstEngine = new MomentumBurstEngine(
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MomentumBurstEngine>>());
        int burstSignals = 0, burstWins = 0, burstLosses = 0;
        decimal burstTotalPnl = 0;

        if (allCandles1Min.Count >= 22)
        {
            var candles1MinIST = allCandles1Min.OrderBy(c => c.Timestamp)
                .Select(c => new Candle
                {
                    Id = c.Id, SymbolId = c.SymbolId, TimeFrame = c.TimeFrame,
                    Timestamp = c.Timestamp.AddHours(5.5),
                    Open = c.Open, High = c.High, Low = c.Low, Close = c.Close,
                    Volume = c.Volume, CreatedAt = c.CreatedAt
                }).ToList();

            for (int m = 22; m < candles1MinIST.Count; m++)
            {
                var lookback1Min = candles1MinIST.Take(m + 1).ToList();
                var burstSignal = burstEngine.Evaluate(symbol, lookback1Min);
                if (burstSignal == null) continue;

                burstSignals++;
                signalsFired++;

                // P&L tracking for burst signal
                string bOutcome = "OPEN";
                decimal bPnl = 0;
                string bHitTime = "";
                int bCandlesToHit = 0;
                var bCandle = candles1MinIST[m];

                for (int j = m + 1; j < candles1MinIST.Count; j++)
                {
                    var fc = candles1MinIST[j];
                    if (fc.Timestamp.Date != bCandle.Timestamp.Date ||
                        fc.Timestamp.TimeOfDay >= new TimeSpan(15, 15, 0))
                    {
                        var exitPrice = candles1MinIST[j - 1].Close;
                        bPnl = burstSignal.Direction == Domain.Enums.SignalType.BuyCall
                            ? exitPrice - burstSignal.Entry : burstSignal.Entry - exitPrice;
                        bOutcome = bPnl >= 0 ? "EXPIRED_WIN" : "EXPIRED_LOSS";
                        bCandlesToHit = j - m;
                        break;
                    }
                    bCandlesToHit = j - m;
                    if (burstSignal.Direction == Domain.Enums.SignalType.BuyCall)
                    {
                        if (fc.Low <= burstSignal.StopLoss) { bOutcome = "SL_HIT"; bPnl = burstSignal.StopLoss - burstSignal.Entry; bHitTime = fc.Timestamp.ToString("HH:mm"); break; }
                        if (fc.High >= burstSignal.Target1) { bOutcome = "TARGET_HIT"; bPnl = burstSignal.Target1 - burstSignal.Entry; bHitTime = fc.Timestamp.ToString("HH:mm"); break; }
                    }
                    else
                    {
                        if (fc.High >= burstSignal.StopLoss) { bOutcome = "SL_HIT"; bPnl = burstSignal.Entry - burstSignal.StopLoss; bHitTime = fc.Timestamp.ToString("HH:mm"); break; }
                        if (fc.Low <= burstSignal.Target1) { bOutcome = "TARGET_HIT"; bPnl = burstSignal.Entry - burstSignal.Target1; bHitTime = fc.Timestamp.ToString("HH:mm"); break; }
                    }
                }

                bool bWin = bOutcome == "TARGET_HIT" || bOutcome == "EXPIRED_WIN";
                if (bWin) { burstWins++; targetHitCount++; }
                else { burstLosses++; slHitCount++; }
                burstTotalPnl += bPnl;
                totalPnLPoints += bPnl;

                if (!setupStats.ContainsKey("Momentum Burst"))
                    setupStats["Momentum Burst"] = (0, 0, 0);
                var bs = setupStats["Momentum Burst"];
                setupStats["Momentum Burst"] = bWin ? (bs.wins + 1, bs.losses, bs.pnl + bPnl) : (bs.wins, bs.losses + 1, bs.pnl + bPnl);

                results.Add(new
                {
                    Date = bCandle.Timestamp.ToString("yyyy-MM-dd"),
                    Time = bCandle.Timestamp.ToString("HH:mm"),
                    Event = "SIGNAL",
                    Setup = "Momentum Burst",
                    Direction = burstSignal.Direction.ToString(),
                    Entry = Math.Round(burstSignal.Entry, 1),
                    StopLoss = Math.Round(burstSignal.StopLoss, 1),
                    Target1 = Math.Round(burstSignal.Target1, 1),
                    RiskReward = burstSignal.RiskReward,
                    Grade = burstSignal.Grade,
                    VolumeConfirmed = burstSignal.VolumeConfirmed,
                    WithTrend = burstSignal.WithTrend,
                    DayType = "Any",
                    Reason = burstSignal.Reason,
                    Outcome = bOutcome,
                    PnLPoints = Math.Round(bPnl, 1),
                    HitTime = bHitTime,
                    CandlesToHit = bCandlesToHit
                });
            }
        }

        // Final compression state
        var finalComp = testTracker.CompressionStates.GetValueOrDefault(symbol);

        return Ok(new
        {
            Symbol = symbol,
            Period = $"Last {daysBack} day(s)",
            TotalCandles = candlesIST.Count,
            // Debug: show what DayClassification actually received
            Debug = new
            {
                DailyDataATR14 = dailyData.ATR14,
                DailyDataPDC = dailyData.PDC,
                DailyDataADX14 = dailyData.ADX14,
                FirstCandleIST = candlesIST.Count > 0 ? new
                {
                    Timestamp = candlesIST[0].Timestamp.ToString("yyyy-MM-dd HH:mm"),
                    candlesIST[0].Open, candlesIST[0].High, candlesIST[0].Low, candlesIST[0].Close,
                    Range = candlesIST[0].High - candlesIST[0].Low
                } : null,
                Second = candlesIST.Count > 1 ? new
                {
                    Timestamp = candlesIST[1].Timestamp.ToString("yyyy-MM-dd HH:mm"),
                    candlesIST[1].Open, candlesIST[1].High, candlesIST[1].Low, candlesIST[1].Close,
                    Range = candlesIST[1].High - candlesIST[1].Low
                } : null,
                Third = candlesIST.Count > 2 ? new
                {
                    Timestamp = candlesIST[2].Timestamp.ToString("yyyy-MM-dd HH:mm"),
                    candlesIST[2].Open, candlesIST[2].High, candlesIST[2].Low, candlesIST[2].Close,
                    Range = candlesIST[2].High - candlesIST[2].Low
                } : null,
                TodayDate = candlesIST.Any() ? candlesIST.Last().Timestamp.Date.ToString("yyyy-MM-dd") : "N/A",
                CandlesMatchingToday = candlesIST.Any() ? candlesIST.Count(c => c.Timestamp.Date == candlesIST.Last().Timestamp.Date) : 0,
                HistoricalCount = historicalCandles.Count
            },
            DayClassification = dayClassResult != null ? new
            {
                DayType = dayClassResult.DayType.ToString(),
                dayClassResult.Confidence
            } : null,
            FinalCompressionState = finalComp != null ? new
            {
                finalComp.IsCompressed,
                finalComp.IsArmed,
                finalComp.AtrContraction,
                RangeHigh = Math.Round(finalComp.RangeHigh, 0),
                RangeLow = Math.Round(finalComp.RangeLow, 0),
                RangeWidth = Math.Round(finalComp.RangeWidth, 0),
                finalComp.TouchesHigh,
                finalComp.TouchesLow
            } : null,
            SignalsFired = signalsFired,
            MomentumBurstAnalysis = new
            {
                Candles1Min = allCandles1Min.Count,
                SignalsFired = burstSignals,
                Wins = burstWins,
                Losses = burstLosses,
                WinRate = (burstWins + burstLosses) > 0
                    ? Math.Round((decimal)burstWins / (burstWins + burstLosses) * 100, 0) : 0,
                TotalPnLPoints = Math.Round(burstTotalPnl, 1)
            },
            CompressionAnalysis = new
            {
                TotalDetections = compressionCount,
                Breakouts = compressionWins + compressionLosses,
                NoBreakout = compressionCount - compressionWins - compressionLosses,
                Wins = compressionWins,
                Losses = compressionLosses,
                WinRate = (compressionWins + compressionLosses) > 0
                    ? Math.Round((decimal)compressionWins / (compressionWins + compressionLosses) * 100, 0) : 0,
                TotalPnLPoints = Math.Round(compressionTotalPnl, 1)
            },
            PnLSummary = new
            {
                TotalSignals = signalsFired,
                TargetHit = targetHitCount,
                SLHit = slHitCount,
                ExpiredWin = expiredWinCount,
                ExpiredLoss = expiredLossCount,
                WinRate = signalsFired > 0 
                    ? Math.Round((decimal)(targetHitCount + expiredWinCount) / signalsFired * 100, 1) : 0,
                TotalPnLPoints = Math.Round(totalPnLPoints, 1),
                PerSetup = setupStats.Select(kvp => new
                {
                    Setup = kvp.Key,
                    Wins = kvp.Value.wins,
                    Losses = kvp.Value.losses,
                    WinRate = (kvp.Value.wins + kvp.Value.losses) > 0
                        ? Math.Round((decimal)kvp.Value.wins / (kvp.Value.wins + kvp.Value.losses) * 100, 0) : 0,
                    PnLPoints = Math.Round(kvp.Value.pnl, 1)
                }).ToList()
            },
            Events = results
        });
    }
}

public class SimulateStateRequest
{
    public string? Symbol { get; set; }
    public string? DayType { get; set; }
    public bool IsCompressed { get; set; }
    public bool IsArmed { get; set; }
    public int SignalsToday { get; set; }
    public bool IsCooldown { get; set; }
}

public class SimulateSignalRequest
{
    public string? Symbol { get; set; }
    public string? Setup { get; set; }
    public bool IsBuyCall { get; set; } = true;
}

public class SimulateTickRequest
{
    public string? Symbol { get; set; }
    public decimal Price { get; set; }
    public decimal Change { get; set; }
    public decimal ChangePercent { get; set; }
}

public class SimulateRadarRequest
{
    public string? Symbol { get; set; }
    public int Score { get; set; }
    public string? Level { get; set; }
}

public class BacktestTodayRequest
{
    public string? Symbol { get; set; }
    public int DaysBack { get; set; } = 1;
}
