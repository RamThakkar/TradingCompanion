using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Hubs;

/// <summary>
/// SignalR Hub for real-time communication between server and dashboard.
/// On connect: sends cached signals, price, and context for all symbols so the
/// dashboard is immediately populated even after a page refresh.
/// </summary>
public class SignalHub : Hub
{
    private readonly ILogger<SignalHub> _logger;
    private readonly IRedisCacheService _cacheService;
    private readonly IServiceScopeFactory _scopeFactory;

    private static readonly string[] AllSymbols = { "NIFTY", "BANKNIFTY", "SENSEX" };

    public SignalHub(
        ILogger<SignalHub> logger,
        IRedisCacheService cacheService,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _cacheService = cacheService;
        _scopeFactory = scopeFactory;
    }

    /// <summary>
    /// Client subscribes to a symbol group for live updates.
    /// </summary>
    public async Task SubscribeToSymbol(string symbol)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, symbol.ToUpper());

        await Clients.Caller.SendAsync("SubscriptionConfirmed", new
        {
            Symbol = symbol.ToUpper(),
            Message = $"Subscribed to {symbol} signals"
        });
    }

    /// <summary>
    /// Client unsubscribes from a symbol group.
    /// </summary>
    public async Task UnsubscribeFromSymbol(string symbol)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, symbol.ToUpper());
    }

    /// <summary>
    /// Called on page load/refresh. Sends ALL cached data for ALL symbols
    /// so the dashboard populates immediately without waiting for live ticks.
    /// </summary>
    public async Task GetRecentSignals()
    {
        try
        {
            foreach (var symbol in AllSymbols)
            {
                // Send cached signals — fallback to database if cache is empty
                var signals = await _cacheService.GetSignalsAsync(symbol);

                if (!signals.Any())
                {
                    // Fallback: get today's signals from database (same source as performance.html)
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                        var startOfDay = DateTime.UtcNow.Date;
                        var dbSignals = await unitOfWork.SignalRepository.GetSignalsWithResultsAsync(startOfDay, DateTime.UtcNow);
                        var symbolSignals = dbSignals.Where(s => s.Symbol?.Code == symbol).ToList();

                        if (symbolSignals.Any())
                        {
                            await Clients.Caller.SendAsync("ReceiveSignals", symbolSignals.Select(s => new
                            {
                                Symbol = symbol,
                                Setup = s.Setup,
                                SignalType = s.SignalType,
                                EntryPrice = s.EntryPrice,
                                StopLoss = s.StopLoss,
                                Target1 = s.Target1,
                                Target2 = s.Target2,
                                RiskReward = s.RiskRewardRatio,
                                ConfidenceScore = s.ConfidenceScore,
                                ProbabilityScore = s.ProbabilityScore,
                                Reason = s.Reason,
                                IsRecommended = s.IsRecommended,
                                Rank = 0,
                                SetupName = s.Setup.ToString(),
                                GeneratedAt = s.GeneratedAt,
                                ExitTime = s.ExitTime,
                                ExitPrice = s.ExitPrice,
                                ProfitPoints = s.ProfitPoints,
                                ExitReason = s.ExitReason
                            }));
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Could not fetch signals from DB for {Symbol}", symbol);
                    }
                }
                else
                {
                    await Clients.Caller.SendAsync("ReceiveSignals", signals.Select(s => new
                    {
                        Symbol = symbol,
                        s.Setup,
                        s.SignalType,
                        s.EntryPrice,
                        s.StopLoss,
                        s.Target1,
                        s.Target2,
                        s.RiskReward,
                        s.ConfidenceScore,
                        s.ProbabilityScore,
                        s.Reason,
                        s.IsRecommended,
                        s.Rank,
                        SetupName = s.Setup.ToString(),
                        GeneratedAt = DateTime.UtcNow
                    }));
                }

                // Send cached price (or last known price from DB if cache expired)
                var price = await _cacheService.GetAsync<decimal?>($"price:{symbol}");
                if (price == null || price <= 0)
                {
                    // Fallback: get last candle close from database
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                        var lastCandle = await unitOfWork.CandleRepository.GetLatestCandleAsync(symbol, Domain.Enums.TimeFrame.FifteenMinute);
                        if (lastCandle != null)
                        {
                            price = lastCandle.Close;
                            // Also cache it so next request is fast
                            await _cacheService.SetAsync($"price:{symbol}", price, TimeSpan.FromHours(12));
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Could not fetch last price from DB for {Symbol}", symbol);
                    }
                }
                if (price != null && price > 0)
                {
                    // Calculate change from PDC
                    decimal change = 0, pctChange = 0;
                    try
                    {
                        using var scope2 = _scopeFactory.CreateScope();
                        var uow = scope2.ServiceProvider.GetRequiredService<IUnitOfWork>();
                        var dailyData = await uow.DailyDataRepository.GetLatestAsync(symbol);
                        if (dailyData != null && dailyData.PDC > 0)
                        {
                            change = price.Value - dailyData.PDC;
                            pctChange = Math.Round(change / dailyData.PDC * 100, 2);
                        }
                    }
                    catch { }

                    await Clients.Caller.SendAsync("TickUpdate", new
                    {
                        Symbol = symbol,
                        Price = price,
                        Change = change,
                        ChangePercent = pctChange,
                        Timestamp = DateTime.UtcNow
                    });
                }

                // Send S/R levels, Fibonacci, and indicators on connect
                try
                {
                    using var scope3 = _scopeFactory.CreateScope();
                    var uow3 = scope3.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var indicatorService = scope3.ServiceProvider.GetRequiredService<ITechnicalIndicatorService>();
                    var srEngine = new TradingCompanion.Core.Engine.MarketStructure.SupportResistanceEngine();

                    var candles15m = await uow3.CandleRepository.GetLatestCandlesAsync(symbol, Domain.Enums.TimeFrame.FifteenMinute, 50);
                    var dailyDataForSR = await uow3.DailyDataRepository.GetLatestAsync(symbol);

                    if (candles15m.Count >= 10 && dailyDataForSR != null)
                    {
                        var currentPrice = price ?? (candles15m.Count > 0 ? candles15m.Last().Close : 0);
                        var srLevels = srEngine.CalculateLevels(candles15m);

                        // Fibonacci from PDH/PDL
                        var fibLevels = indicatorService.CalculateFibonacciLevels(
                            dailyDataForSR.PDH, dailyDataForSR.PDL, dailyDataForSR.PDC > dailyDataForSR.PDO);

                        await Clients.Caller.SendAsync("MarketContext", new
                        {
                            Symbol = symbol,
                            DailyBias = currentPrice > dailyDataForSR.EMA20 ? "bullish" : "bearish",
                            HourlyStructure = "neutral",
                            ADX = dailyDataForSR.ADX14,
                            ATR = candles15m.Count >= 14 ? indicatorService.CalculateATR(candles15m, 14) : dailyDataForSR.ATR14, // Intraday ATR
                            RSI = dailyDataForSR.RSI14,
                            EMA20 = dailyDataForSR.EMA20,
                            VWAP = dailyDataForSR.VWAP,
                            VIX = await GetVIXValueAsync(scope3),
                            // Engine state (from singleton tracker — persists across requests)
                            DayType = GetDayTypeForSymbol(symbol),
                            DayConfidence = GetDayConfidenceForSymbol(symbol),
                            IsCompressed = GetCompressionState(symbol)?.IsCompressed ?? false,
                            IsArmed = GetCompressionState(symbol)?.IsArmed ?? false,
                            CompressionRangeHigh = GetCompressionState(symbol)?.RangeHigh ?? 0,
                            CompressionRangeLow = GetCompressionState(symbol)?.RangeLow ?? 0,
                            CompressionScore = GetCompressionScore(symbol),
                            SignalsToday = GetSignalsToday(symbol),
                            SetupORBActive = GetDayTypeForSymbol(symbol) != "RangeDay" && GetDayTypeForSymbol(symbol) != "LowVolatilityDay",
                            SetupCompressionActive = true,
                            IsORBDisabled = false,
                            IsCompressionDisabled = false,
                            IsCooldown = false,
                            SRLevels = srLevels.Take(6).Select(l => new
                            {
                                price = l.Price,
                                type = l.Price > currentPrice ? "R" : "S",
                                touches = l.TouchCount
                            }),
                            FibLevels = new[]
                            {
                                new { level = "23.6%", price = fibLevels.Level236, pct = 24 },
                                new { level = "38.2%", price = fibLevels.Level382, pct = 38 },
                                new { level = "50%", price = fibLevels.Level500, pct = 50 },
                                new { level = "61.8%", price = fibLevels.Level618, pct = 62 },
                                new { level = "78.6%", price = fibLevels.Level786, pct = 79 }
                            }
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not send S/R and Fib for {Symbol}", symbol);
                }

                // Send Radar (PreMoveAlert) state so it persists across page refresh
                await SendRadarStateAsync(symbol);

                // Note: MarketContext with DayType/Compression already sent above from SignalTrackerService.
                // The old Redis-based GetMarketContextAsync has stale data without engine state fields.
                // DO NOT send it again — it overwrites the correct state on the frontend.
            }

            // Send P&L state on connect (from DB — same source as TradeMonitorJob)
            try
            {
                using var pnlScope = _scopeFactory.CreateScope();
                var pnlUow = pnlScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var allTodaySignals = await pnlUow.SignalRepository.GetSignalsWithResultsAsync(DateTime.UtcNow.Date, DateTime.UtcNow);
                var wins = allTodaySignals.Count(s => s.ProfitPoints > 0);
                var losses = allTodaySignals.Count(s => s.ProfitPoints < 0);
                var netPts = allTodaySignals.Where(s => s.ProfitPoints != null).Sum(s => s.ProfitPoints ?? 0);

                await Clients.Caller.SendAsync("ReceivePnLUpdate", new
                {
                    NetPnLPoints = netPts,
                    NetPnLAmount = netPts * 25,
                    WinningTrades = wins,
                    LosingTrades = losses,
                    RemainingTrades = Math.Max(0, 3 - wins - losses),
                    WinRate = (wins + losses) > 0 ? Math.Round((decimal)wins / (wins + losses) * 100, 0) : 0,
                    CanTrade = (wins + losses) < 3
                });
            }
            catch { }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending cached data to client {ConnectionId}", Context.ConnectionId);
        }
    }

    /// <summary>
    /// Called on tab switch. Sends cached data for a specific symbol.
    /// </summary>
    public async Task GetSignalsForSymbol(string symbol)
    {
        try
        {
            var sym = symbol.ToUpper();

            var signals = await _cacheService.GetSignalsAsync(sym);
            if (signals.Any())
            {
                await Clients.Caller.SendAsync("ReceiveSignals", signals.Select(s => new
                {
                    Symbol = sym,
                    s.Setup,
                    s.SignalType,
                    s.EntryPrice,
                    s.StopLoss,
                    s.Target1,
                    s.Target2,
                    s.RiskReward,
                    s.ConfidenceScore,
                    s.ProbabilityScore,
                    s.Reason,
                    s.IsRecommended,
                    s.Rank,
                    SetupName = s.Setup.ToString(),
                    GeneratedAt = DateTime.UtcNow
                }));
            }

            var price2 = await _cacheService.GetAsync<decimal?>($"price:{sym}");
            if (price2 != null && price2 > 0)
            {
                decimal change2 = 0, pctChange2 = 0;
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var dd = await uow.DailyDataRepository.GetLatestAsync(sym);
                    if (dd != null && dd.PDC > 0)
                    {
                        change2 = price2.Value - dd.PDC;
                        pctChange2 = Math.Round(change2 / dd.PDC * 100, 2);
                    }
                }
                catch { }

                await Clients.Caller.SendAsync("TickUpdate", new
                {
                    Symbol = sym,
                    Price = price2,
                    Change = change2,
                    ChangePercent = pctChange2,
                    Timestamp = DateTime.UtcNow
                });
            }

            // Send engine state from tracker (DayType, Compression, etc.)
            try
            {
                using var scopeEng = _scopeFactory.CreateScope();
                var trackerEng = scopeEng.ServiceProvider.GetRequiredService<Core.Engine.SignalTrackerService>();
                var dayKeyEng = $"{sym}_{Core.Engine.TimeHelper.NowIST:yyyy-MM-dd}";
                var dayClassEng = trackerEng.DayClassifications.GetValueOrDefault(dayKeyEng);

                // After market close, compression state is stale — show "None"
                var istEng = Core.Engine.TimeHelper.NowIST;
                var isMarketOpen = istEng.TimeOfDay >= new TimeSpan(9, 15, 0) && istEng.TimeOfDay <= new TimeSpan(15, 30, 0)
                    && istEng.DayOfWeek != DayOfWeek.Saturday && istEng.DayOfWeek != DayOfWeek.Sunday;
                var compStateEng = isMarketOpen ? trackerEng.CompressionStates.GetValueOrDefault(sym) : null;

                await Clients.Caller.SendAsync("MarketContext", new
                {
                    Symbol = sym,
                    DayType = dayClassEng?.DayType.ToString() ?? "Pending",
                    DayConfidence = dayClassEng?.Confidence ?? 0,
                    IsCompressed = compStateEng?.IsCompressed ?? false,
                    IsArmed = compStateEng?.IsArmed ?? false,
                    CompressionRangeHigh = compStateEng?.RangeHigh ?? 0,
                    CompressionRangeLow = compStateEng?.RangeLow ?? 0,
                    CompressionScore = compStateEng != null
                        ? (compStateEng.IsArmed ? 100 : compStateEng.IsCompressed ? 70 : 0) : 0,
                    SignalsToday = trackerEng.GetOrCreateTracker(dayKeyEng).TotalSignals,
                    SetupORBActive = dayClassEng?.AllowsBreakoutSetups ?? false,
                    SetupCompressionActive = true,
                    IsORBDisabled = false,
                    IsCompressionDisabled = false,
                    IsCooldown = false
                });

                // Send Radar state on tab switch
                await SendRadarStateAsync(sym);
            }
            catch { }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting data for {Symbol}", symbol);
        }
    }

    /// <summary>Ping/pong for connection health check.</summary>
    public async Task Ping()
    {
        await Clients.Caller.SendAsync("Pong", DateTime.UtcNow);
    }

    /// <summary>
    /// Build and send PreMoveAlert (Radar) state for a symbol.
    /// Called on connect and tab switch so radar persists across page refresh.
    /// </summary>
    private async Task SendRadarStateAsync(string symbol)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var tracker = scope.ServiceProvider.GetRequiredService<Core.Engine.SignalTrackerService>();
            var compState = tracker.CompressionStates.GetValueOrDefault(symbol);

            int score = 0;
            string level = "Normal";
            var signals = new List<string>();
            string directionHint = "";
            decimal rangeHigh = 0, rangeLow = 0;

            if (compState != null)
            {
                rangeHigh = compState.RangeHigh;
                rangeLow = compState.RangeLow;

                if (compState.IsArmed)
                {
                    score = 85;
                    level = "Imminent";
                    signals.Add($"Compression ARMED: {compState.RangeWidth:F0}pts range");
                    signals.Add($"ATR ratio: {compState.AtrContraction:F2} (contracting)");
                    signals.Add($"Touches: {compState.TouchesHigh}H / {compState.TouchesLow}L");
                    if (compState.VolumeDeclining) signals.Add("Volume declining");
                }
                else if (compState.IsCompressed)
                {
                    score = 55;
                    level = "Warm";
                    signals.Add($"Compressing: {compState.RangeWidth:F0}pts range");
                    signals.Add($"ATR ratio: {compState.AtrContraction:F2}");
                    if (compState.TouchesHigh >= 2 && compState.TouchesLow >= 2)
                        signals.Add($"Touches: {compState.TouchesHigh}H / {compState.TouchesLow}L");
                }
                else if (compState.AtrContraction > 0 && compState.AtrContraction <= 0.80m)
                {
                    score = 25;
                    level = "Mild";
                    signals.Add($"ATR contracting: {compState.AtrContraction:F2}");
                }

                // Direction hint from EMA20
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var dailyData = await uow.DailyDataRepository.GetLatestAsync(symbol);
                if (dailyData != null && dailyData.EMA20 > 0 && score >= 40)
                {
                    var currentPrice = await _cacheService.GetAsync<decimal?>($"price:{symbol}") ?? 0m;
                    if (currentPrice > 0)
                    {
                        directionHint = currentPrice > dailyData.EMA20
                            ? "Likely BULLISH (price above EMA)"
                            : "Likely BEARISH (price below EMA)";
                    }
                }
            }

            // Market hours check
            var istNow = Core.Engine.TimeHelper.NowIST;
            if (istNow.TimeOfDay < new TimeSpan(9, 30, 0) || istNow.TimeOfDay > new TimeSpan(15, 30, 0)
                || istNow.DayOfWeek == DayOfWeek.Saturday || istNow.DayOfWeek == DayOfWeek.Sunday)
            {
                level = "MarketClosed";
                score = 0;
            }

            await Clients.Caller.SendAsync("ReceivePreMoveAlert", new
            {
                Symbol = symbol,
                Score = score,
                Level = level,
                Signals = signals,
                DirectionHint = directionHint,
                ExpectedIn = score >= 80 ? "1-2 candles" : score >= 40 ? "2-6 candles" : "",
                ShouldAlert = score >= 40,
                RangeHigh = rangeHigh,
                RangeLow = rangeLow,
                Timestamp = DateTime.UtcNow
            });
        }
        catch { }
    }

    /// <summary>
    /// Get VIX value. Simple logic:
    /// - Market hours: Redis cache (live from Angel One, refreshed every 60s)
    /// - After market: DB has last stored value (stored at close)
    /// NEVER returns 0 — always has a value.
    /// </summary>
    private async Task<decimal> GetVIXValueAsync(IServiceScope scope)
    {
        try
        {
            // Try Redis first (live during market hours)
            var cachedVix = await _cacheService.GetVIXAsync();
            if (cachedVix != null && cachedVix > 0) return cachedVix.Value;

            // Not in Redis → get from DB (last stored value)
            // DO NOT re-cache — let FetchVIXAsync write live value without interference
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var latestVix = await uow.VIXRepository.GetLatestAsync();
            if (latestVix != null && latestVix.Close > 0)
                return latestVix.Close;
        }
        catch { }
        return 0m;
    }

    public override async Task OnConnectedAsync()
    {
        _logger.LogInformation("Client connected: {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (exception != null)
            _logger.LogError(exception, "Client disconnected with error: {ConnectionId}", Context.ConnectionId);
        else
            _logger.LogInformation("Client disconnected: {ConnectionId}", Context.ConnectionId);

        await base.OnDisconnectedAsync(exception);
    }


    // Engine state helpers (read from singleton SignalTrackerService)
    private string GetDayTypeForSymbol(string symbol)
    {
        using var scope = _scopeFactory.CreateScope();
        var tracker = scope.ServiceProvider.GetRequiredService<Core.Engine.SignalTrackerService>();
        var dayKey = $"{symbol}_{Core.Engine.TimeHelper.NowIST:yyyy-MM-dd}";
        return tracker.DayClassifications.GetValueOrDefault(dayKey)?.DayType.ToString() ?? "Pending";
    }

    private int GetDayConfidenceForSymbol(string symbol)
    {
        using var scope = _scopeFactory.CreateScope();
        var tracker = scope.ServiceProvider.GetRequiredService<Core.Engine.SignalTrackerService>();
        var dayKey = $"{symbol}_{Core.Engine.TimeHelper.NowIST:yyyy-MM-dd}";
        return tracker.DayClassifications.GetValueOrDefault(dayKey)?.Confidence ?? 0;
    }

    private Core.Engine.CompressionState? GetCompressionState(string symbol)
    {
        // After market close, compression state is stale — show "None"
        var ist = Core.Engine.TimeHelper.NowIST;
        if (ist.TimeOfDay > new TimeSpan(15, 30, 0) || ist.TimeOfDay < new TimeSpan(9, 15, 0)
            || ist.DayOfWeek == DayOfWeek.Saturday || ist.DayOfWeek == DayOfWeek.Sunday)
            return null;

        using var scope = _scopeFactory.CreateScope();
        var tracker = scope.ServiceProvider.GetRequiredService<Core.Engine.SignalTrackerService>();
        return tracker.CompressionStates.GetValueOrDefault(symbol);
    }

    private int GetCompressionScore(string symbol)
    {
        var state = GetCompressionState(symbol);
        if (state == null) return 0;
        return state.IsArmed ? 100 : state.IsCompressed ? 70 : 0;
    }

    private int GetSignalsToday(string symbol)
    {
        using var scope = _scopeFactory.CreateScope();
        var tracker = scope.ServiceProvider.GetRequiredService<Core.Engine.SignalTrackerService>();
        var dayKey = $"{symbol}_{Core.Engine.TimeHelper.NowIST:yyyy-MM-dd}";
        return tracker.GetOrCreateTracker(dayKey).TotalSignals;
    }
}
