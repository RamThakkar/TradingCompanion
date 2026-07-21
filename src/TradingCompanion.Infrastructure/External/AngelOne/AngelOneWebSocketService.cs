using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;
using TradingCompanion.Core.Engine;
using TradingCompanion.Core.Engine.MarketStructure;

namespace TradingCompanion.Infrastructure.External.AngelOne;

/// <summary>
/// Connects to Angel One SmartAPI WebSocket v2 (smart-stream).
/// Receives BINARY tick data, builds multi-timeframe candles, stores in DB + Redis,
/// and triggers signal generation on 15-min candle close.
/// 
/// WebSocket URL: wss://smartapisocket.angelone.in/smart-stream
/// Protocol: Binary (struct-packed tick data)
/// Auth: query params - clientCode, feedToken, apiKey
/// Subscription: JSON message with action=1 (subscribe), mode 1=LTP/2=Quote/3=SnapQuote
/// 
/// Exchange types: 1=NSE, 2=NFO, 3=BSE
/// Token format: { exchangeType: 1, tokens: ["99926000"] } for NIFTY
/// </summary>
public class AngelOneWebSocketService : BackgroundService
{
    private const string WebSocketUrl = "wss://smartapisocket.angelone.in/smart-stream";

    private readonly ILogger<AngelOneWebSocketService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRedisCacheService _cacheService;
    private readonly AngelOneAuthService _authService;
    private readonly IEventBroadcaster _eventBroadcaster;
    private readonly ExpiryService _expiryService;

    private ClientWebSocket? _webSocket;
    private int _reconnectAttempts;
    private const int MaxReconnectAttempts = 15;

    // Symbol configuration: Code → AngelOne Token
    // NIFTY=99926000 (NSE), BANKNIFTY=99926009 (NSE), SENSEX=99919000 (BSE)
    // INDIA VIX=99926004 (NSE) — volatility index
    private readonly Dictionary<string, string> _symbolTokens = new()
    {
        { "NIFTY", "99926000" },
        { "BANKNIFTY", "99926009" },
        { "SENSEX", "99919000" }
    };

    // VIX token (fetched via REST API — NOT available via WebSocket)
    private const string VIX_TOKEN = "99926017";
    private const string VIX_SYMBOL = "INDIA VIX";
    private DateTime _lastVixFetchTime = DateTime.MinValue;
    private DateTime _lastMarketDataFetchTime = DateTime.MinValue;
    private readonly Dictionary<string, decimal> _pdcCache = new(); // In-memory PDC for fast change calc on every tick

    // Reverse lookup: token → symbol code
    private readonly Dictionary<string, string> _tokenToSymbol;

    // Track which tokens are FUTURES (for volume-only processing — price comes from spot)
    private readonly HashSet<string> _futuresTokens = new();

    // Multi-timeframe candle builders per symbol
    private readonly Dictionary<string, MultiTimeframeCandleBuilder> _candleBuilders = new();

    public AngelOneWebSocketService(
        ILogger<AngelOneWebSocketService> logger,
        IServiceScopeFactory scopeFactory,
        IRedisCacheService cacheService,
        AngelOneAuthService authService,
        IConfiguration configuration,
        IEventBroadcaster eventBroadcaster,
        ExpiryService expiryService)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _cacheService = cacheService;
        _authService = authService;
        _eventBroadcaster = eventBroadcaster;
        _expiryService = expiryService;

        _tokenToSymbol = _symbolTokens.ToDictionary(kv => kv.Value, kv => kv.Key);

        foreach (var symbol in _symbolTokens.Keys)
        {
            _candleBuilders[symbol] = new MultiTimeframeCandleBuilder(symbol);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait for app to fully start
        await Task.Delay(5000, stoppingToken);

        _logger.LogInformation("Angel One WebSocket Service starting...");

        // Authenticate first
        if (!await _authService.AuthenticateAsync())
        {
            _logger.LogError("Initial auth failed. Retrying in 30s...");
            await Task.Delay(30000, stoppingToken);
            if (!await _authService.AuthenticateAsync())
            {
                _logger.LogError("Auth failed twice. WebSocket will not start.");
                return;
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndStreamAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _reconnectAttempts++;
                var delay = Math.Min(5000 * _reconnectAttempts, 60000);

                _logger.LogError(ex, "WebSocket error (attempt {A}/{M}). Reconnecting in {D}ms...",
                    _reconnectAttempts, MaxReconnectAttempts, delay);

                if (_reconnectAttempts >= MaxReconnectAttempts)
                {
                    _logger.LogWarning("Max reconnects. Re-authenticating...");
                    await _authService.RefreshAuthenticationAsync();
                    _reconnectAttempts = 0;
                }

                await Task.Delay(delay, stoppingToken);
            }
        }
    }

    private async Task ConnectAndStreamAsync(CancellationToken ct)
    {
        var feedToken = _authService.GetFeedToken();
        var clientCode = _authService.GetClientCode();
        var apiKey = _authService.GetApiKey();

        // Guard: if auth failed, skip connection attempt
        if (string.IsNullOrEmpty(feedToken) || string.IsNullOrEmpty(clientCode))
        {
            _logger.LogWarning("Cannot connect to WebSocket — missing feed token or client code. Retrying auth...");
            await _authService.RefreshAuthenticationAsync();
            feedToken = _authService.GetFeedToken();
            clientCode = _authService.GetClientCode();
            if (string.IsNullOrEmpty(feedToken))
            {
                throw new InvalidOperationException("Auth refresh failed, cannot get feed token");
            }
        }

        // Connect with auth params in query string
        var wsUrl = $"{WebSocketUrl}?clientCode={clientCode}&feedToken={feedToken}&apiKey={apiKey}";

        _webSocket?.Dispose(); // Dispose previous socket before creating new one
        _webSocket = new ClientWebSocket();
        await _webSocket.ConnectAsync(new Uri(wsUrl), ct);
        _reconnectAttempts = 0;

        _logger.LogInformation("Connected to Angel One WebSocket (smart-stream)");

        // Ensure ExpiryService has futures tokens BEFORE subscribing.
        // On mid-day restart, _expiryCache is empty → no futures subscription → volume=0.
        // This fetches instrument master (~50MB) once to populate futures token cache.
        try
        {
            var futuresCheck = _expiryService.GetFuturesTokens();
            if (futuresCheck.Count == 0)
            {
                _logger.LogInformation("Futures token cache empty — fetching instrument master...");
                await _expiryService.RefreshExpiryDataAsync();
                var afterRefresh = _expiryService.GetFuturesTokens();
                _logger.LogInformation("Futures tokens loaded: {Count} symbols", afterRefresh.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to refresh expiry data on startup — volume may be 0");
        }

        // Subscribe to all symbols in SnapQuote mode (mode=3 gives full OHLCV)
        await SubscribeAsync(ct);

        // Immediately fetch market data (PDC) so change/pct is correct from first tick
        _ = FetchMarketDataAsync();

        // Process binary messages
        await ProcessBinaryMessagesAsync(ct);
    }

    /// <summary>
    /// Subscribe to market data feeds.
    /// Action: 1=Subscribe, 2=Unsubscribe
    /// Mode: 1=LTP, 2=Quote, 3=SnapQuote (full data)
    /// 
    /// IMPORTANT: NIFTY & BANKNIFTY are on NSE (exchangeType=1),
    /// SENSEX is on BSE (exchangeType=3). Must send separate subscriptions.
    /// </summary>
    private async Task SubscribeAsync(CancellationToken ct)
    {
        // NSE tokens (NIFTY, BANKNIFTY — VIX fetched via REST, not WebSocket)
        var nseTokens = new[] { "99926000", "99926009" };
        // BSE tokens (SENSEX)
        var bseTokens = new[] { "99919000" };

        // NFO/BFO futures tokens — for VOLUME data (spot index doesn't have volume)
        var futuresTokens = _expiryService.GetFuturesTokens();
        var nfoTokens = futuresTokens
            .Where(kv => kv.Value.exchange == "NFO")
            .Select(kv => kv.Value.token)
            .ToArray();
        var bfoTokens = futuresTokens
            .Where(kv => kv.Value.exchange == "BFO")
            .Select(kv => kv.Value.token)
            .ToArray();

        // Map futures tokens back to symbol codes for volume routing
        foreach (var (sym, (token, _)) in futuresTokens)
        {
            if (!string.IsNullOrEmpty(token) && !_tokenToSymbol.ContainsKey(token))
            {
                _tokenToSymbol[token] = sym;
                _futuresTokens.Add(token); // Track which tokens are futures (for volume-only processing)
            }
        }

        // Build token list for subscription — Spot in Quote mode (mode=2)
        var spotTokenList = new List<object>
        {
            new Dictionary<string, object> { ["exchangeType"] = 1, ["tokens"] = nseTokens },  // NSE spot
            new Dictionary<string, object> { ["exchangeType"] = 3, ["tokens"] = bseTokens }   // BSE spot
        };

        var spotSubscribeMsg = new Dictionary<string, object>
        {
            ["action"] = 1,
            ["params"] = new Dictionary<string, object>
            {
                ["mode"] = 2,
                ["tokenList"] = spotTokenList.ToArray()
            }
        };

        var spotJson = JsonSerializer.Serialize(spotSubscribeMsg);
        await _webSocket!.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(spotJson)), WebSocketMessageType.Text, true, ct);

        // Subscribe FUTURES separately in SnapQuote mode (mode=3) — mode 2 doesn't include volume for FUTIDX
        if (nfoTokens.Length > 0 || bfoTokens.Length > 0)
        {
            var futTokenList = new List<object>();
            if (nfoTokens.Length > 0)
                futTokenList.Add(new Dictionary<string, object> { ["exchangeType"] = 2, ["tokens"] = nfoTokens });
            if (bfoTokens.Length > 0)
                futTokenList.Add(new Dictionary<string, object> { ["exchangeType"] = 4, ["tokens"] = bfoTokens });

            var futSubscribeMsg = new Dictionary<string, object>
            {
                ["action"] = 1,
                ["params"] = new Dictionary<string, object>
                {
                    ["mode"] = 3,  // SnapQuote for futures — includes volume
                    ["tokenList"] = futTokenList.ToArray()
                }
            };

            var futJson = JsonSerializer.Serialize(futSubscribeMsg);
            await _webSocket!.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(futJson)), WebSocketMessageType.Text, true, ct);
        }

        _logger.LogInformation(
            "Subscribed: Spot (NSE:{NSE}, BSE:{BSE}) + Futures (NFO:{NFO}, BFO:{BFO})",
            string.Join(",", nseTokens), string.Join(",", bseTokens),
            string.Join(",", nfoTokens), string.Join(",", bfoTokens));
    }

    /// <summary>
    /// Process incoming binary tick messages from WebSocket v2.
    /// Binary format: subscription_mode(1B) | exchange_type(1B) | token(25B) | 
    ///   sequence_number(8B) | exchange_timestamp(8B) | last_traded_price(8B) | ...
    /// Prices are in paise (divide by 100 for rupees).
    /// </summary>
    private async Task ProcessBinaryMessagesAsync(CancellationToken ct)
    {
        var buffer = new byte[4096];

        while (_webSocket != null && _webSocket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            try
            {
                var result = await _webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    _logger.LogWarning("WebSocket closed by server");
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Binary && result.Count > 0)
                {
                    await ProcessBinaryTickAsync(buffer, result.Count);
                }
                else if (result.MessageType == WebSocketMessageType.Text)
                {
                    // Could be a heartbeat or error message
                    var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    _logger.LogDebug("Text message received: {Msg}", text.Length > 100 ? text[..100] : text);
                }
            }
            catch (WebSocketException ex)
            {
                _logger.LogError(ex, "WebSocket receive error");
                break;
            }
        }
    }

    /// <summary>
    /// Parse binary tick data from Angel One WebSocket v2.
    /// 
    /// Quote mode (mode=2) binary layout (61 bytes):
    /// [0]    subscription_mode (1 byte, uint8)
    /// [1]    exchange_type (1 byte, uint8)
    /// [2-26] token (25 bytes, string null-terminated)
    /// [27-34] sequence_number (8 bytes, int64 LE)
    /// [35-42] exchange_timestamp (8 bytes, int64 LE, epoch ms)
    /// [43-50] last_traded_price (8 bytes, int64 LE, in paise)
    /// [51-54] last_traded_qty (4 bytes, int32 LE) -- in Quote mode
    /// [55-58] avg_traded_price (4 bytes, int32 LE, in paise) -- in Quote mode  
    /// [59-62] volume_trade_today (4 bytes, int32 LE) -- in Quote mode
    /// ... (more fields in SnapQuote mode)
    /// 
    /// For LTP mode (mode=1): only first 51 bytes.
    /// </summary>
    private async Task ProcessBinaryTickAsync(byte[] data, int length)
    {
        try
        {
            if (length < 51) return; // Minimum LTP packet size

            // Parse token (bytes 2-26, null-terminated string)
            var token = ParseToken(data, 2, 25);

            if (string.IsNullOrEmpty(token) || !_tokenToSymbol.TryGetValue(token, out var symbol))
                return;

            // Parse last traded price (bytes 43-50, int64 in paise)
            var ltpPaise = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(43, 8));
            var ltp = ltpPaise / 100m; // Convert paise to rupees

            // Parse volume if available (Quote mode, byte 59+)
            decimal volume = 0;
            if (length >= 63)
            {
                volume = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(59, 4));
            }

            // FUTURES tokens → only extract volume during market hours
            if (_futuresTokens.Contains(token))
            {
                var futNow = TimeHelper.NowIST;
                var futMarketHours = futNow.TimeOfDay >= new TimeSpan(9, 15, 0) && futNow.TimeOfDay <= new TimeSpan(15, 31, 0)
                    && futNow.DayOfWeek != DayOfWeek.Saturday && futNow.DayOfWeek != DayOfWeek.Sunday;
                if (futMarketHours && _candleBuilders.TryGetValue(symbol, out var futBuilder))
                {
                    // Try parsing volume from different offsets for SnapQuote mode
                    // SnapQuote has more fields — volume may be at a later offset
                    decimal futVolume = volume; // Default: already parsed from byte 59
                    if (futVolume <= 0 && length >= 67)
                    {
                        // Try int64 at offset 59 (some FUTIDX tokens use 8-byte volume)
                        futVolume = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(59, 8));
                    }

                    if (futVolume > 0)
                    {
                        futBuilder.UpdateVolume(futVolume, futNow);
                    }
                    else
                    {
                        // Log once per minute for diagnosis
                        if (futNow.Second == 0)
                            _logger.LogDebug("Futures tick {Symbol} token={Token}: len={Len}, vol_i32={Vol32}, ltp={LTP:F2}",
                                symbol, token, length, volume, ltp);
                    }
                }
                }
                return;
            }

            var now = TimeHelper.NowIST;
            var isMarketHours = now.TimeOfDay >= new TimeSpan(9, 15, 0) && now.TimeOfDay <= new TimeSpan(15, 31, 0)
                                && now.DayOfWeek != DayOfWeek.Saturday && now.DayOfWeek != DayOfWeek.Sunday;

            // === CHANGE VALUES: Always calculate from PDC (instant, every tick) ===
            // PDC loaded from DB once per symbol per session, then pure memory math.
            decimal change = 0;
            decimal pctChange = 0;

            if (ltp > 0)
            {
                if (!_pdcCache.TryGetValue(symbol, out var pdc))
                {
                    // First tick: load PDC from DB (one time only)
                    try
                    {
                        using var pdcScope = _scopeFactory.CreateScope();
                        var pdcUow = pdcScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                        var dbData = await pdcUow.DailyDataRepository.GetLatestAsync(symbol);
                        pdc = dbData?.PDC ?? 0;
                        _pdcCache[symbol] = pdc;
                        if (pdc > 0) _logger.LogInformation("PDC loaded for {Symbol}: {PDC:F2}", symbol, pdc);
                    }
                    catch { _pdcCache[symbol] = 0; }
                }

                if (pdc > 0)
                {
                    change = ltp - pdc;
                    pctChange = Math.Round(change / pdc * 100, 2);
                }
            }

            // Update cache with latest price (throttled — not every tick)
            await _cacheService.SetAsync($"price:{symbol}", ltp, TimeSpan.FromMinutes(5));

            // Broadcast tick to dashboard (change values direct from Angel One)
            await _eventBroadcaster.BroadcastTickAsync(symbol, new
            {
                Symbol = symbol,
                Price = ltp,
                Change = change,
                ChangePercent = pctChange,
                Volume = volume,
                Timestamp = now
            });

            // Feed to candle builders — ONLY during market hours (9:15-15:30 IST)
            // Ghost candles from overnight stale ticks corrupt ALL analysis
            if (isMarketHours && _candleBuilders.TryGetValue(symbol, out var builder))
            {
                var completedCandles = builder.AddTick(ltp, volume, now);

                foreach (var candle in completedCandles)
                {
                    await OnCandleCompletedAsync(symbol, candle);
                }
            }

            // Fetch VIX via REST API every 60 seconds (not available via WebSocket)
            if ((now - _lastVixFetchTime).TotalSeconds >= 60)
            {
                _lastVixFetchTime = now;
                _ = FetchVIXAsync(); // Fire and forget — don't block tick processing
            }

            // Fetch market data (change/pct) from Angel One every 30 seconds
            if ((now - _lastMarketDataFetchTime).TotalSeconds >= 30)
            {
                _lastMarketDataFetchTime = now;
                _ = FetchMarketDataAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing binary tick");
        }
    }

    private static string ParseToken(byte[] data, int offset, int length)
    {
        // Find null terminator
        var end = offset + length;
        var len = 0;
        for (var i = offset; i < end; i++)
        {
            if (data[i] == 0) break;
            len++;
        }
        if (len == 0) return string.Empty;
        return Encoding.ASCII.GetString(data, offset, len).Trim();
    }

    /// <summary>
    /// Parse a JSON element as decimal — handles both Number and String types.
    /// Angel One API returns values as String ("123.45") or Number (123.45) depending on version.
    /// </summary>
    private static decimal ParseJsonDecimal(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number)
            return element.GetDecimal();
        if (element.ValueKind == JsonValueKind.String && decimal.TryParse(element.GetString(), out var val))
            return val;
        return 0;
    }

    /// <summary>
    /// Called when a candle closes. Stores in SQL + Redis and triggers signal engine on 15-min close.
    /// BUG FIX: Now checks for existing candle before insert (prevents crash on WebSocket reconnect).
    /// </summary>
    private async Task OnCandleCompletedAsync(string symbol, CompletedCandle completed)
    {
        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var symbolEntity = await unitOfWork.SymbolRepository.GetByCodeAsync(symbol);
        if (symbolEntity == null) return;

        // BUG FIX: Check if candle already exists (prevents duplicate insert on reconnect/overlap)
        var exists = await unitOfWork.CandleRepository.HasCandleByIdAsync(symbolEntity.Id, completed.TimeFrame, completed.Timestamp);
        if (exists)
        {
            _logger.LogDebug("{Symbol} {TF} candle already exists at {Time:HH:mm}, skipping insert",
                symbol, completed.TimeFrame, completed.Timestamp);
            // Still trigger signal generation even if candle already stored
            goto TriggerSignals;
        }

        // Store in SQL Server
        var candleEntity = new Candle
        {
            SymbolId = symbolEntity.Id,
            TimeFrame = completed.TimeFrame,
            Timestamp = completed.Timestamp,
            Open = completed.Open,
            High = completed.High,
            Low = completed.Low,
            Close = completed.Close,
            Volume = completed.Volume,
            CreatedAt = DateTime.UtcNow
        };

        await unitOfWork.CandleRepository.AddAsync(candleEntity);

        try
        {
            await unitOfWork.SaveChangesAsync();
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException ex)
            when (ex.InnerException?.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) == true
               || ex.InnerException?.Message.Contains("unique", StringComparison.OrdinalIgnoreCase) == true)
        {
            // Race condition: another thread/process inserted the same candle between our check and insert.
            // This is expected during WebSocket reconnection. Safe to ignore.
            _logger.LogDebug("{Symbol} {TF} duplicate candle at {Time:HH:mm} caught by DB constraint — safe to ignore",
                symbol, completed.TimeFrame, completed.Timestamp);
            goto TriggerSignals;
        }

        _logger.LogDebug("{Symbol} {TF} candle stored: O={O:F2} H={H:F2} L={L:F2} C={C:F2}",
            symbol, completed.TimeFrame, completed.Open, completed.High, completed.Low, completed.Close);

        TriggerSignals:
        // Trigger signal generation based on time of day:
        // 9:15-10:30: trigger on 5-min candle close (morning scalp setups)
        // 10:30+: trigger on 15-min candle close (main session setups)
        var timeOfDay = completed.Timestamp.TimeOfDay;

        // Trigger signal generation on EVERY 5-min candle close (all day)
        // This ensures dashboard updates every 5 min (not just every 15 min after 10:30)
        if (completed.TimeFrame == TimeFrame.FiveMinute)
        {
            await TriggerSignalGenerationAsync(scope.ServiceProvider, symbol, symbolEntity.Id, TimeFrame.FiveMinute);
        }

        // DISABLED: Momentum Burst (Setup 8) — 26% WR / -182 pts in 60-day backtest.
        // Fires counter-trend signals that contradict compression radar direction.
        // Do NOT re-enable without full re-validation.
        // if (completed.TimeFrame == TimeFrame.OneMinute)
        // {
        //     await TriggerMomentumBurstAsync(scope.ServiceProvider, symbol, symbolEntity.Id);
        // }
    }

    /// <summary>
    /// Trigger Momentum Burst (Setup 8) on 1-min candle close.
    /// Fetches last 25 one-min candles and evaluates for burst pattern.
    /// </summary>
    private async Task TriggerMomentumBurstAsync(IServiceProvider sp, string symbolCode, long symbolId)
    {
        try
        {
            var unitOfWork = sp.GetRequiredService<IUnitOfWork>();
            var burstEngine = sp.GetRequiredService<MomentumBurstEngine>();

            // Get last 25 one-min candles
            var candles1Min = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbolCode, TimeFrame.OneMinute, 25);

            if (candles1Min.Count < 22) return;

            var signal = burstEngine.Evaluate(symbolCode, candles1Min);
            if (signal == null) return;

            _logger.LogInformation(
                "MOMENTUM BURST [{Grade}] {Symbol} {Dir} @ {Entry} | SL: {SL} | T1: {T1} | R:R {RR}",
                signal.Grade, symbolCode, signal.Direction, signal.Entry,
                signal.StopLoss, signal.Target1, signal.RiskReward);

            // Broadcast to dashboard
            var signalResult = new Domain.Models.SignalResult
            {
                Symbol = symbolCode,
                SignalType = signal.Direction,
                Setup = SetupType.Setup8_LunchBreakRange, // Reuse enum slot
                SetupName = "Momentum Burst",
                EntryPrice = signal.Entry,
                StopLoss = signal.StopLoss,
                Target1 = signal.Target1,
                Target2 = signal.Target2,
                RiskRewardRatio = signal.RiskReward,
                ConfidenceScore = signal.Grade == "A+" ? 95 : signal.Grade == "A" ? 85 : 75,
                ProbabilityScore = signal.VolumeConfirmed ? 90 : 75,
                Reason = signal.Reason,
                GeneratedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(10), // Short expiry for scalp
                IsRecommended = true,
                Rank = 1,
                MarketContext = $"Momentum Burst | R:R {signal.RiskReward} | {(signal.VolumeConfirmed ? "Vol 2x+" : "Vol ?")} | Scalp"
            };

            await _eventBroadcaster.BroadcastSignalAsync(symbolCode, signalResult);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in MomentumBurst evaluation for {Symbol}", symbolCode);
        }
    }

    /// <summary>
    /// Fetch India VIX via Angel One REST API (LTP endpoint).
    /// Called every 60 seconds during market hours.
    /// Token: 99926017, Exchange: NSE, Symbol: INDIA VIX
    /// </summary>
    private async Task FetchVIXAsync()
    {
        try
        {
            if (!_authService.IsAuthenticated())
            {
                _logger.LogWarning("VIX fetch skipped: not authenticated");
                return;
            }

            using var client = _authService.CreateAuthenticatedClient();
            var payload = new
            {
                exchange = "NSE",
                tradingsymbol = VIX_SYMBOL,
                symboltoken = VIX_TOKEN
            };

            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await client.PostAsync("/rest/secure/angelbroking/order/v1/getLtpData", content);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("VIX fetch failed: HTTP {Status}", response.StatusCode);
                return;
            }

            var body = await response.Content.ReadAsStringAsync();
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("data", out var data))
            {
                var ltp = data.TryGetProperty("ltp", out var ltpProp) ? ltpProp.GetDecimal() : 0;
                if (ltp <= 0 && data.TryGetProperty("close", out var closeProp)) ltp = closeProp.GetDecimal();

                if (ltp > 0 && ltp < 100) // VIX sanity check (typically 8-50)
                {
                    await _cacheService.SetVIXAsync(ltp);
                    _logger.LogInformation("VIX LIVE: {VIX:F2}", ltp);
                }
                else
                {
                    _logger.LogWarning("VIX fetch: invalid value {Value}", ltp);
                }
            }
            else
            {
                _logger.LogWarning("VIX fetch: no 'data' in response");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "VIX REST fetch failed");
        }
    }

    /// <summary>
    /// Fetch market data (LTP + close/PDC) for all indices from Angel One REST API.
    /// Called on startup + every 5 minutes during market hours.
    /// <summary>
    /// Fetch market data (change, percentChange) directly from Angel One REST API.
    /// Called every 30 seconds. Caches values so tick broadcasts use them.
    /// </summary>
    private async Task FetchMarketDataAsync()
    {
        try
        {
            if (!_authService.IsAuthenticated())
            {
                // JWT expired — re-authenticate (WebSocket uses feedToken, REST needs JWT)
                _logger.LogInformation("REST API auth expired, re-authenticating...");
                await _authService.RefreshAuthenticationAsync();
                if (!_authService.IsAuthenticated()) return;
            }

            using var client = _authService.CreateAuthenticatedClient();

            var payload = new
            {
                mode = "FULL",
                exchangeTokens = new Dictionary<string, string[]>
                {
                    ["NSE"] = new[] { "99926000", "99926009" },
                    ["BSE"] = new[] { "99919000" }
                }
            };

            var json = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await client.PostAsync("/rest/secure/angelbroking/market/v1/quote/", content);
            if (!response.IsSuccessStatusCode)
            {
                var errBody = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("Market data API {Status}: {Body}", response.StatusCode, errBody.Length > 200 ? errBody[..200] : errBody);
                return;
            }

            var body = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (!root.TryGetProperty("data", out var data)) return;
            if (!data.TryGetProperty("fetched", out var fetched)) return;

            foreach (var item in fetched.EnumerateArray())
            {
                var token = item.TryGetProperty("symbolToken", out var tokenProp) ? tokenProp.GetString() : "";
                if (string.IsNullOrEmpty(token) || !_tokenToSymbol.TryGetValue(token, out var sym)) continue;

                var netChange = item.TryGetProperty("netChange", out var ncProp) ? ParseJsonDecimal(ncProp) : 0;
                var pctChange = item.TryGetProperty("percentChange", out var pcProp) ? ParseJsonDecimal(pcProp) : 0;
                var close = item.TryGetProperty("close", out var closeProp) ? ParseJsonDecimal(closeProp) : 0;

                // CRITICAL: Use Angel One's "close" (previous day close) as authoritative PDC.
                // This fixes SENSEX wrong change sign when DB DailyData has stale/incorrect PDC.
                if (close > 0)
                {
                    var oldPdc = _pdcCache.TryGetValue(sym, out var prev) ? prev : 0m;
                    if (oldPdc != close)
                    {
                        _pdcCache[sym] = close;
                        if (oldPdc > 0)
                            _logger.LogInformation("PDC corrected for {Symbol}: {Old:F2} → {New:F2} (Angel One API)", sym, oldPdc, close);
                        else
                            _logger.LogInformation("PDC set for {Symbol}: {PDC:F2} (Angel One API)", sym, close);
                    }
                }

                await _cacheService.SetAsync($"change:{sym}", new ChangeData
                {
                    Change = netChange,
                    ChangePercent = Math.Round(pctChange, 2),
                    PreviousClose = close
                }, TimeSpan.FromMinutes(2));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Market data fetch failed: {Msg}", ex.Message);
        }
    }

    /// <summary>
    /// 
    /// Flow:
    /// 1. Load candles for the active timeframe
    /// 2. Run Multi-Timeframe Analysis (Daily bias + 1H structure)
    /// 3. Calculate Support/Resistance levels
    /// 4. Run Signal Engine (all setups)
    /// 5. Grade each signal (A+/A/B/C/D)
    /// 6. Only broadcast Grade B or above
    /// </summary>
    private async Task TriggerSignalGenerationAsync(
        IServiceProvider sp, string symbolCode, long symbolId, TimeFrame triggerTimeFrame)
    {
        try
        {
            _logger.LogInformation("TRIGGER [{Symbol}] Starting signal generation (TF={TF})", symbolCode, triggerTimeFrame);
            var unitOfWork = sp.GetRequiredService<IUnitOfWork>();
            var indicatorService = sp.GetRequiredService<ITechnicalIndicatorService>();

            // Get candles for the active timeframe
            var candles = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbolCode, triggerTimeFrame, 50);

            if (candles.Count < 5)
            {
                _logger.LogWarning("Signal skipped for {Symbol}: only {Count} candles (need 5+)", symbolCode, candles.Count);
                return;
            }

            // Get 15-min candles for MTF analysis (build 1H from them)
            var fifteenMinCandles = triggerTimeFrame == TimeFrame.FifteenMinute
                ? candles
                : await unitOfWork.CandleRepository.GetLatestCandlesAsync(symbolCode, TimeFrame.FifteenMinute, 50);

            // Get daily data
            var dailyData = await _cacheService.GetDailyDataAsync(symbolCode);
            if (dailyData == null)
                dailyData = await unitOfWork.DailyDataRepository.GetLatestAsync(symbolCode);
            if (dailyData == null)
            {
                _logger.LogWarning("Signal skipped for {Symbol}: DailyData is null (run daily-data-fetcher job)", symbolCode);
                return;
            }

            // Get daily candles for MTF analysis
            var dailyCandles = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbolCode, TimeFrame.Daily, 30);

            // ===== ALWAYS: Broadcast MTF + Indicators (runs on every candle close) =====
            try
            {
                var currentPrice = candles.Last().Close;
                var dailyBias = dailyData.EMA20 > 0 ? (currentPrice > dailyData.EMA20 ? "bullish" : "bearish") : "neutral";
                var mtfHourly = MultiTimeframeAnalyzer.Build1HourCandles(fifteenMinCandles);
                var hourlyEma = mtfHourly.Count >= 10 ? indicatorService.CalculateEMA(mtfHourly, 10) : 0;
                var hourlyBias = hourlyEma > 0 ? (currentPrice > hourlyEma ? "bullish" : "bearish") : "neutral";
                var ema15m = fifteenMinCandles.Count >= 10 ? indicatorService.CalculateEMA(fifteenMinCandles, 10) : 0;
                var bias15m = ema15m > 0 ? (currentPrice > ema15m ? "bullish" : "bearish") : "neutral";
                var ema5m = candles.Count >= 10 ? indicatorService.CalculateEMA(candles, 10) : 0;
                var bias5m = ema5m > 0 ? (currentPrice > ema5m ? "bullish" : "bearish") : "neutral";

                // Stage 6: Include engine state (day classification + compression) for dashboard
                var trackerService = sp.GetRequiredService<SignalTrackerService>();
                var dayKey = $"{symbolCode}_{TimeHelper.NowIST:yyyy-MM-dd}";
                var dayClass = trackerService.DayClassifications.GetValueOrDefault(dayKey);
                var compressionState = trackerService.CompressionStates.GetValueOrDefault(symbolCode);
                var tracker = trackerService.GetOrCreateTracker(dayKey);

                // Calculate intraday ATR from 5-min candles (not daily ATR which is 800+ pts)
                var intradayAtr = candles.Count >= 14 ? indicatorService.CalculateATR(candles, 14) : 0;

                await _eventBroadcaster.BroadcastMarketContextAsync(new
                {
                    Symbol = symbolCode,
                    DailyBias = dailyBias,
                    HourlyStructure = hourlyBias,
                    Min15Bias = bias15m,
                    Min5Bias = bias5m,
                    ADX = dailyData.ADX14,
                    ATR = intradayAtr,  // Intraday 5-min ATR (useful for trading)
                    RSI = dailyData.RSI14,
                    EMA20 = dailyData.EMA20,
                    VWAP = dailyData.VWAP,
                    VIX = await _cacheService.GetVIXAsync() ?? 0m,
                    // Engine state for dashboard (Stage 6 frontend rebuild)
                    DayType = dayClass?.DayType.ToString() ?? "Pending",
                    DayConfidence = dayClass?.Confidence ?? 0,
                    IsCompressed = compressionState?.IsCompressed ?? false,
                    IsArmed = compressionState?.IsArmed ?? false,
                    CompressionRangeHigh = compressionState?.RangeHigh ?? 0,
                    CompressionRangeLow = compressionState?.RangeLow ?? 0,
                    CompressionScore = compressionState != null
                        ? (compressionState.IsArmed ? 100 : compressionState.IsCompressed ? 70 : 0) : 0,
                    SignalsToday = tracker.TotalSignals,
                    SetupORBActive = dayClass?.AllowsBreakoutSetups ?? false,
                    SetupCompressionActive = dayClass?.AllowsCompressionSetups ?? true,
                    IsORBDisabled = tracker.IsSetupDisabled("ORB"),
                    IsCompressionDisabled = tracker.IsSetupDisabled("COMPRESSION"),
                    IsCooldown = tracker.IsInCooldown(TimeHelper.NowIST)
                });
            }
            catch (Exception bcastEx) { _logger.LogError(bcastEx, "TRIGGER [{Symbol}] BROADCAST FAILED: {Msg}", symbolCode, bcastEx.Message); }

            // ===== PRE-MOVE ALERT (now synced with CompressionDetectionEngine for consistency) =====
            try
            {
                // Use CompressionDetectionEngine state (same source as Engine State Bar)
                // This ensures Movement Radar and Compression State Bar are ALWAYS in sync
                var trackerForPreMove = sp.GetRequiredService<SignalTrackerService>();
                var compState = trackerForPreMove.CompressionStates.GetValueOrDefault(symbolCode);

                int preMoveScore = 0;
                string preMoveLevel = "Normal";
                var signals = new List<string>();
                string directionHint = "";
                decimal rangeHigh = 0, rangeLow = 0;

                if (compState != null)
                {
                    rangeHigh = compState.RangeHigh;
                    rangeLow = compState.RangeLow;

                    if (compState.IsArmed)
                    {
                        preMoveScore = 85;
                        preMoveLevel = "Imminent";
                        signals.Add($"Compression ARMED: {compState.RangeWidth:F0}pts range");
                        signals.Add($"ATR ratio: {compState.AtrContraction:F2} (contracting)");
                        signals.Add($"Touches: {compState.TouchesHigh}H / {compState.TouchesLow}L");
                        if (compState.VolumeDeclining) signals.Add("Volume declining ✓");
                    }
                    else if (compState.IsCompressed)
                    {
                        preMoveScore = 55;
                        preMoveLevel = "Warm";
                        signals.Add($"Compressing: {compState.RangeWidth:F0}pts range");
                        signals.Add($"ATR ratio: {compState.AtrContraction:F2}");
                        if (compState.TouchesHigh >= 2 && compState.TouchesLow >= 2)
                            signals.Add($"Touches: {compState.TouchesHigh}H / {compState.TouchesLow}L");
                    }
                    else if (compState.AtrContraction > 0 && compState.AtrContraction <= 0.80m)
                    {
                        preMoveScore = 25;
                        preMoveLevel = "Mild";
                        signals.Add($"ATR contracting: {compState.AtrContraction:F2}");
                    }

                    // Direction hint from EMA20
                    var currentPrice = candles.Last().Close;
                    var ema = dailyData.EMA20;
                    if (ema > 0 && preMoveScore >= 40)
                    {
                        directionHint = currentPrice > ema
                            ? "Likely BULLISH (price above EMA)"
                            : "Likely BEARISH (price below EMA)";
                    }
                }

                // Check market hours
                var istForPreMove = TimeHelper.NowIST;
                if (istForPreMove.TimeOfDay < new TimeSpan(9, 30, 0) || istForPreMove.TimeOfDay > new TimeSpan(15, 30, 0)
                    || istForPreMove.DayOfWeek == DayOfWeek.Saturday || istForPreMove.DayOfWeek == DayOfWeek.Sunday)
                {
                    preMoveLevel = "MarketClosed";
                    preMoveScore = 0;
                }

                await _eventBroadcaster.BroadcastPreMoveAlertAsync(new
                {
                    Symbol = symbolCode,
                    Score = preMoveScore,
                    Level = preMoveLevel,
                    Signals = signals,
                    DirectionHint = directionHint,
                    ExpectedIn = preMoveScore >= 80 ? "1-2 candles" : preMoveScore >= 40 ? "2-6 candles" : "",
                    ShouldAlert = preMoveScore >= 40,
                    RangeHigh = rangeHigh,
                    RangeLow = rangeLow,
                    Timestamp = DateTime.UtcNow
                });
            }
            catch (Exception pmEx)
            {
                _logger.LogWarning(pmEx, "PreMove alert failed for {Symbol}", symbolCode);
            }

            // ===== SPEC ENGINE (Phase 4 — replaces SimpleSignalEngine) =====
            var specEngine = sp.GetRequiredService<SpecSignalEngine>();
            var vixForClassification = await _cacheService.GetVIXAsync() ?? 14m;
            var isExpiry = _expiryService.IsExpiryDay(symbolCode);

            // CRITICAL: Always use 5-min candles for SpecEngine regardless of trigger timeframe.
            // Bug: was passing 15-min candles after 10:30 → DayClassification & Compression never worked.
            var candles5MinForSpec = triggerTimeFrame == TimeFrame.FiveMinute
                ? candles
                : await unitOfWork.CandleRepository.GetLatestCandlesAsync(symbolCode, TimeFrame.FiveMinute, 50);

            // Get historical candles for day classification averages
            var historicalCandles = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbolCode, TimeFrame.FiveMinute, 500); // ~4 days of 5-min data for 20-day avg

            var specSignal = specEngine.Evaluate(
                symbolCode, candles5MinForSpec, historicalCandles, dailyData, vixForClassification, vixForClassification * 0.97m, isExpiry);

            if (specSignal != null)
            {
                _logger.LogInformation(
                    "SPEC SIGNAL [{Grade}] {Symbol} {Setup} {Dir} @ {Entry} | SL: {SL} | T1: {T1} | R:R {RR} | Vol: {Vol} | Day: {Day}",
                    specSignal.Grade, symbolCode, specSignal.Setup,
                    specSignal.Direction, specSignal.Entry,
                    specSignal.StopLoss, specSignal.Target1,
                    specSignal.RiskReward, specSignal.VolumeConfirmed, specSignal.DayType);

                // Broadcast as SignalResult to dashboard
                var signalResult = new Domain.Models.SignalResult
                {
                    Symbol = symbolCode,
                    SignalType = specSignal.Direction,
                    Setup = specSignal.Setup.Contains("ORB") ? SetupType.Setup1_OpeningRangeBreakout
                        : SetupType.Setup8_LunchBreakRange, // Compression Breakout
                    SetupName = specSignal.Setup,
                    EntryPrice = specSignal.Entry,
                    StopLoss = specSignal.StopLoss,
                    Target1 = specSignal.Target1,
                    Target2 = specSignal.Target2,
                    RiskRewardRatio = specSignal.RiskReward,
                    ConfidenceScore = specSignal.Grade == "A+" ? 90 : specSignal.Grade == "A" ? 80 : 70,
                    ProbabilityScore = specSignal.VolumeConfirmed ? 85 : 70,
                    Reason = specSignal.Reason,
                    GeneratedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                    IsRecommended = specSignal.Grade == "A+" || specSignal.Grade == "A",
                    Rank = 1,
                    MarketContext = $"Day: {specSignal.DayType} | R:R {specSignal.RiskReward} | {(specSignal.VolumeConfirmed ? "Vol ✓" : "Vol ?")} | {(specSignal.WithTrend ? "With trend" : "Counter")}"
                };

                await _eventBroadcaster.BroadcastSignalAsync(symbolCode, signalResult);

                // Save to DB
                try
                {
                    var dbSignal = new Signal
                    {
                        SymbolId = symbolId,
                        Setup = specSignal.Setup.Contains("ORB") ? SetupType.Setup1_OpeningRangeBreakout
                            : SetupType.Setup8_LunchBreakRange,
                        SignalType = specSignal.Direction,
                        EntryPrice = specSignal.Entry,
                        StopLoss = specSignal.StopLoss,
                        Target1 = specSignal.Target1,
                        Target2 = specSignal.Target2,
                        RiskRewardRatio = specSignal.RiskReward,
                        ConfidenceScore = specSignal.Grade == "A+" ? 90 : specSignal.Grade == "A" ? 80 : 70,
                        ProbabilityScore = specSignal.VolumeConfirmed ? 85 : 70,
                        Reason = $"[SPEC] {specSignal.Reason}",
                        GeneratedAt = DateTime.UtcNow,
                        ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                        IsRecommended = true,
                        Rank = 1,
                        IsTaken = false,
                        IsConfirmed = false,
                        CreatedAt = DateTime.UtcNow
                    };
                    await unitOfWork.SignalRepository.AddAsync(dbSignal);
                    await unitOfWork.SaveChangesAsync();

                    // Auto-create TradeJournal
                    var existingTrade = await unitOfWork.TradeJournalRepository.GetActiveTradeAsync(symbolCode);
                    if (existingTrade == null)
                    {
                        var direction = specSignal.Direction == SignalType.BuyCall ? "Long" : "Short";
                        var trade = new TradeJournal
                        {
                            SymbolId = symbolId,
                            SignalId = dbSignal.Id,
                            Direction = direction,
                            EntryPrice = specSignal.Entry,
                            StopLoss = specSignal.StopLoss,
                            Target1 = specSignal.Target1,
                            Target2 = specSignal.Target2,
                            Quantity = 1,
                            Status = TradeStatus.Open,
                            SetupUsed = specSignal.Setup,
                            Notes = $"[SPEC] {specSignal.Grade} | R:R {specSignal.RiskReward} | Day: {specSignal.DayType}",
                            EntryTime = DateTime.UtcNow,
                            CreatedAt = DateTime.UtcNow
                        };
                        await unitOfWork.TradeJournalRepository.AddAsync(trade);
                        await unitOfWork.SaveChangesAsync();
                        _logger.LogInformation("SPEC-TRADE: {Symbol} {Dir} @ {Entry} | SL: {SL} | T1: {T1} | Setup: {Setup}",
                            symbolCode, direction, specSignal.Entry, specSignal.StopLoss, specSignal.Target1, specSignal.Setup);
                    }
                }
                catch { /* Save failure is non-critical */ }

                return; // Spec engine found a signal — don't run complex engine
            }

            // SpecEngine returned null — no setup conditions met. This is normal.
            // Old 15-setup SignalEngine has been REMOVED (was generating wrong signals).

            // === RE-BROADCAST engine state AFTER spec engine runs ===
            // Initial broadcast runs BEFORE specEngine.Evaluate() which sets DayType/Compression.
            // This ensures dashboard gets the UPDATED state.
            try
            {
                var trackerPost = sp.GetRequiredService<SignalTrackerService>();
                var dayKeyPost = $"{symbolCode}_{TimeHelper.NowIST:yyyy-MM-dd}";
                var dayClassPost = trackerPost.DayClassifications.GetValueOrDefault(dayKeyPost);
                var compStatePost = trackerPost.CompressionStates.GetValueOrDefault(symbolCode);
                var trackerStatePost = trackerPost.GetOrCreateTracker(dayKeyPost);

                if (dayClassPost != null)
                {
                    var intradayAtrPost = candles.Count >= 14 ? indicatorService.CalculateATR(candles, 14) : 0;
                    var currentPricePost = candles.Last().Close;
                    var dailyBiasPost = dailyData.EMA20 > 0 ? (currentPricePost > dailyData.EMA20 ? "bullish" : "bearish") : "neutral";

                    await _eventBroadcaster.BroadcastMarketContextAsync(new
                    {
                        Symbol = symbolCode,
                        DailyBias = dailyBiasPost,
                        HourlyStructure = "neutral",
                        Min15Bias = "neutral",
                        Min5Bias = "neutral",
                        ADX = dailyData.ADX14,
                        ATR = intradayAtrPost,
                        RSI = dailyData.RSI14,
                        EMA20 = dailyData.EMA20,
                        VWAP = dailyData.VWAP,
                        VIX = await _cacheService.GetVIXAsync() ?? 0m,
                        DayType = dayClassPost.DayType.ToString(),
                        DayConfidence = dayClassPost.Confidence,
                        IsCompressed = compStatePost?.IsCompressed ?? false,
                        IsArmed = compStatePost?.IsArmed ?? false,
                        CompressionRangeHigh = compStatePost?.RangeHigh ?? 0,
                        CompressionRangeLow = compStatePost?.RangeLow ?? 0,
                        CompressionScore = compStatePost != null
                            ? (compStatePost.IsArmed ? 100 : compStatePost.IsCompressed ? 70
                                : compStatePost.AtrContraction > 0 && compStatePost.AtrContraction <= 0.50m ? 25 : 0) : 0,
                        SignalsToday = trackerStatePost.TotalSignals,
                        SetupORBActive = dayClassPost.AllowsBreakoutSetups,
                        SetupCompressionActive = dayClassPost.AllowsCompressionSetups,
                        IsORBDisabled = trackerStatePost.IsSetupDisabled("ORB"),
                        IsCompressionDisabled = trackerStatePost.IsSetupDisabled("COMPRESSION"),
                        IsCooldown = trackerStatePost.IsInCooldown(TimeHelper.NowIST)
                    });
                }
            }
            catch { /* Non-critical */ }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TRIGGER [{Symbol}] FATAL ERROR: {Message}", symbolCode, ex.Message);
        }
    }

    /// <summary>
    /// Determine if today is an expiry day for a specific symbol.
    /// 
    /// Weekly expiry schedule (as of 2026):
    /// - NIFTY: Tuesday (weekly)
    /// - SENSEX: Thursday (weekly) — was Friday, moved to Thursday
    /// - BANKNIFTY: Monthly only (last Wednesday of the month)
    /// 
    /// Note: If the scheduled expiry day is a holiday, expiry moves to previous trading day.
    /// TODO: Integrate with Angel One API or NSE holiday calendar for dynamic detection.
    /// </summary>
    private static bool IsExpiryDayForSymbol(string symbolCode, DateTime date)
    {
        return symbolCode.ToUpper() switch
        {
            "NIFTY" => date.DayOfWeek == DayOfWeek.Tuesday,        // Weekly Tuesday expiry
            "SENSEX" => date.DayOfWeek == DayOfWeek.Thursday,      // Weekly Thursday expiry
            "BANKNIFTY" => IsLastWednesday(date),                   // Monthly last Wednesday
            _ => false
        };
    }

    /// <summary>
    /// Monthly expiry: last trading day of the month for each symbol.
    /// - NIFTY monthly: last Tuesday of the month
    /// - SENSEX monthly: last Thursday of the month
    /// - BANKNIFTY monthly: last Wednesday of the month
    /// </summary>
    private static bool IsMonthlyExpiryForSymbol(string symbolCode, DateTime date)
    {
        return symbolCode.ToUpper() switch
        {
            "NIFTY" => IsLastDayOfWeekInMonth(date, DayOfWeek.Tuesday),
            "SENSEX" => IsLastDayOfWeekInMonth(date, DayOfWeek.Thursday),
            "BANKNIFTY" => IsLastWednesday(date),
            _ => false
        };
    }

    private static bool IsLastWednesday(DateTime date)
    {
        if (date.DayOfWeek != DayOfWeek.Wednesday) return false;
        return IsLastDayOfWeekInMonth(date, DayOfWeek.Wednesday);
    }

    private static bool IsLastDayOfWeekInMonth(DateTime date, DayOfWeek targetDay)
    {
        if (date.DayOfWeek != targetDay) return false;
        var lastDay = new DateTime(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
        while (lastDay.DayOfWeek != targetDay) lastDay = lastDay.AddDays(-1);
        return date.Date == lastDay.Date;
    }

    private static bool IsLastThursday(DateTime date)
    {
        if (date.DayOfWeek != DayOfWeek.Thursday) return false;
        return IsLastDayOfWeekInMonth(date, DayOfWeek.Thursday);
    }

    private static bool IsQuarterlyExpiry(DateTime date) =>
        IsLastThursday(date) && (date.Month % 3 == 0);

    public override async Task StopAsync(CancellationToken ct)
    {
        if (_webSocket?.State == WebSocketState.Open)
        {
            await _webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stopping", ct);
            _webSocket.Dispose();
        }
        _logger.LogInformation("Angel One WebSocket stopped");
        await base.StopAsync(ct);
    }
}

// ===== INTERNAL HELPERS =====

internal class CompletedCandle
{
    public TimeFrame TimeFrame { get; set; }
    public DateTime Timestamp { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }
}

internal class MultiTimeframeCandleBuilder
{
    private readonly string _symbol;
    private readonly Dictionary<TimeFrame, SingleCandleBuilder> _builders;
    private readonly DailyCandleBuilder _dailyBuilder;

    public MultiTimeframeCandleBuilder(string symbol)
    {
        _symbol = symbol;
        _builders = new()
        {
            { TimeFrame.OneMinute, new SingleCandleBuilder(TimeFrame.OneMinute, 1) },
            { TimeFrame.FiveMinute, new SingleCandleBuilder(TimeFrame.FiveMinute, 5) },
            { TimeFrame.FifteenMinute, new SingleCandleBuilder(TimeFrame.FifteenMinute, 15) }
        };
        _dailyBuilder = new DailyCandleBuilder();
    }

    public List<CompletedCandle> AddTick(decimal price, decimal volume, DateTime timestamp)
    {
        var completed = new List<CompletedCandle>();
        foreach (var (_, builder) in _builders)
        {
            var candle = builder.AddTick(price, volume, timestamp);
            if (candle != null) completed.Add(candle);
        }

        // Daily candle: accumulates all day, completes at 3:30 PM IST (market close)
        var dailyCandle = _dailyBuilder.AddTick(price, volume, timestamp);
        if (dailyCandle != null) completed.Add(dailyCandle);

        return completed;
    }

    /// <summary>
    /// Update volume from futures tick (price comes from spot, volume from futures).
    /// Called when a futures token tick is received — only updates volume counters.
    /// </summary>
    public void UpdateVolume(decimal cumulativeVolume, DateTime timestamp)
    {
        foreach (var (_, builder) in _builders)
        {
            builder.UpdateFuturesVolume(cumulativeVolume, timestamp);
        }
        _dailyBuilder.UpdateFuturesVolume(cumulativeVolume);
    }
}

internal class SingleCandleBuilder
{
    private readonly TimeFrame _timeFrame;
    private readonly int _intervalMinutes;
    private DateTime _periodStart;
    private decimal _open, _high, _low, _close, _volume;
    private decimal _lastCumulativeVolume; // BUG 3 FIX: track cumulative volume for delta calc
    private bool _hasData;

    public SingleCandleBuilder(TimeFrame timeFrame, int intervalMinutes)
    {
        _timeFrame = timeFrame;
        _intervalMinutes = intervalMinutes;
    }

    /// <summary>
    /// Add a tick to the candle builder.
    /// BUG 3 FIX: volume parameter is CUMULATIVE (volume_trade_today from Angel One).
    /// We compute delta = current - last to get per-candle volume.
    /// </summary>
    public CompletedCandle? AddTick(decimal price, decimal cumulativeVolume, DateTime timestamp)
    {
        var periodStart = GetPeriodStart(timestamp);
        CompletedCandle? completed = null;

        if (_hasData && periodStart != _periodStart)
        {
            completed = new CompletedCandle
            {
                TimeFrame = _timeFrame,
                Timestamp = _periodStart,
                Open = _open, High = _high, Low = _low, Close = _close,
                Volume = _volume
            };
            _hasData = false;
        }

        // Calculate volume delta (cumulative → per-candle)
        decimal volumeDelta = 0;
        if (_lastCumulativeVolume > 0 && cumulativeVolume >= _lastCumulativeVolume)
        {
            volumeDelta = cumulativeVolume - _lastCumulativeVolume;
        }
        else if (cumulativeVolume > 0 && _lastCumulativeVolume == 0)
        {
            // First tick of the day — use raw value as initial
            volumeDelta = 0;
        }
        _lastCumulativeVolume = cumulativeVolume;

        if (!_hasData)
        {
            _periodStart = periodStart;
            _open = _high = _low = _close = price;
            _volume = volumeDelta;
            _hasData = true;
        }
        else
        {
            _high = Math.Max(_high, price);
            _low = Math.Min(_low, price);
            _close = price;
            _volume += volumeDelta;
        }

        return completed;
    }

    private DateTime GetPeriodStart(DateTime ts)
    {
        var mins = (ts.Minute / _intervalMinutes) * _intervalMinutes;
        return new DateTime(ts.Year, ts.Month, ts.Day, ts.Hour, mins, 0, ts.Kind);
    }

    /// <summary>
    /// Update volume from futures tick (separate from spot price tick).
    /// Futures volume is cumulative — compute delta same as spot volume.
    /// </summary>
    private decimal _lastFuturesCumulativeVolume;

    public void UpdateFuturesVolume(decimal cumulativeVolume, DateTime timestamp)
    {
        if (cumulativeVolume <= 0) return;

        decimal volumeDelta = 0;
        if (_lastFuturesCumulativeVolume > 0 && cumulativeVolume >= _lastFuturesCumulativeVolume)
        {
            volumeDelta = cumulativeVolume - _lastFuturesCumulativeVolume;
        }
        _lastFuturesCumulativeVolume = cumulativeVolume;

        if (_hasData && volumeDelta > 0)
        {
            _volume += volumeDelta;
        }
    }
}

/// <summary>
/// BUG 2 FIX: Builds a DAILY candle from real-time ticks.
/// Accumulates OHLCV for the entire trading day (9:15 AM - 3:30 PM IST).
/// Completes and emits the daily candle at 3:30 PM (market close).
/// </summary>
internal class DailyCandleBuilder
{
    private static readonly TimeSpan MarketOpen = new(9, 15, 0);
    private static readonly TimeSpan MarketClose = new(15, 30, 0);

    private DateTime _tradingDate;
    private decimal _open, _high, _low, _close, _volume;
    private decimal _lastCumulativeVolume;
    private bool _hasData;
    private bool _emittedToday;

    public CompletedCandle? AddTick(decimal price, decimal cumulativeVolume, DateTime timestamp)
    {
        var timeOfDay = timestamp.TimeOfDay;
        var today = timestamp.Date;

        // Reset on new trading day
        if (today != _tradingDate)
        {
            _tradingDate = today;
            _hasData = false;
            _emittedToday = false;
            _lastCumulativeVolume = 0;
        }

        // Only process ticks within market hours
        if (timeOfDay < MarketOpen || timeOfDay > MarketClose) return null;

        // Already emitted today's daily candle — don't accumulate more
        if (_emittedToday) return null;

        // Volume delta from cumulative
        decimal volumeDelta = 0;
        if (_lastCumulativeVolume > 0 && cumulativeVolume >= _lastCumulativeVolume)
        {
            volumeDelta = cumulativeVolume - _lastCumulativeVolume;
        }
        _lastCumulativeVolume = cumulativeVolume;

        if (!_hasData)
        {
            _open = _high = _low = _close = price;
            _volume = 0;
            _hasData = true;
        }
        else
        {
            _high = Math.Max(_high, price);
            _low = Math.Min(_low, price);
            _close = price;
            _volume += volumeDelta;
        }

        // Emit daily candle at market close (3:30 PM IST)
        if (timeOfDay >= MarketClose && _hasData)
        {
            _emittedToday = true;
            return new CompletedCandle
            {
                TimeFrame = TimeFrame.Daily,
                Timestamp = _tradingDate, // Daily candle timestamp = the date
                Open = _open,
                High = _high,
                Low = _low,
                Close = _close,
                Volume = _volume
            };
        }

        return null;
    }

    /// <summary>Update volume from futures tick.</summary>
    public void UpdateFuturesVolume(decimal cumulativeVolume)
    {
        if (cumulativeVolume <= 0 || !_hasData) return;

        decimal volumeDelta = 0;
        if (_lastCumulativeVolume > 0 && cumulativeVolume >= _lastCumulativeVolume)
        {
            volumeDelta = cumulativeVolume - _lastCumulativeVolume;
        }

        if (volumeDelta > 0) _volume += volumeDelta;
    }
}



/// <summary>Cached change data from Angel One REST API (fetched every 30s).</summary>
public class ChangeData
{
    public decimal Change { get; set; }
    public decimal ChangePercent { get; set; }
    public decimal PreviousClose { get; set; }
}
