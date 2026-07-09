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

    private ClientWebSocket? _webSocket;
    private int _reconnectAttempts;
    private const int MaxReconnectAttempts = 15;

    // Symbol configuration: Code → AngelOne Token
    // NIFTY=99926000 (NSE), BANKNIFTY=99926009 (NSE), SENSEX=99919000 (BSE)
    private readonly Dictionary<string, string> _symbolTokens = new()
    {
        { "NIFTY", "99926000" },
        { "BANKNIFTY", "99926009" },
        { "SENSEX", "99919000" }
    };

    // Reverse lookup: token → symbol code
    private readonly Dictionary<string, string> _tokenToSymbol;

    // Multi-timeframe candle builders per symbol
    private readonly Dictionary<string, MultiTimeframeCandleBuilder> _candleBuilders = new();

    public AngelOneWebSocketService(
        ILogger<AngelOneWebSocketService> logger,
        IServiceScopeFactory scopeFactory,
        IRedisCacheService cacheService,
        AngelOneAuthService authService,
        IConfiguration configuration,
        IEventBroadcaster eventBroadcaster)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _cacheService = cacheService;
        _authService = authService;
        _eventBroadcaster = eventBroadcaster;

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

        // Connect with auth params in query string
        var wsUrl = $"{WebSocketUrl}?clientCode={clientCode}&feedToken={feedToken}&apiKey={apiKey}";

        _webSocket = new ClientWebSocket();
        await _webSocket.ConnectAsync(new Uri(wsUrl), ct);
        _reconnectAttempts = 0;

        _logger.LogInformation("Connected to Angel One WebSocket (smart-stream)");

        // Subscribe to all symbols in SnapQuote mode (mode=3 gives full OHLCV)
        await SubscribeAsync(ct);

        // Process binary messages
        await ProcessBinaryMessagesAsync(ct);
    }

    /// <summary>
    /// Subscribe to market data feeds.
    /// Action: 1=Subscribe, 2=Unsubscribe
    /// Mode: 1=LTP, 2=Quote, 3=SnapQuote (full data)
    /// </summary>
    private async Task SubscribeAsync(CancellationToken ct)
    {
        // Subscribe in Quote mode (mode=2) for OHLCV data
        // Note: "params" is the Angel One API field name but it's a C# keyword,
        // so we use a Dictionary to serialize with the correct key name.
        var subscribeMsg = new Dictionary<string, object>
        {
            ["action"] = 1,
            ["params"] = new Dictionary<string, object>
            {
                ["mode"] = 2,
                ["tokenList"] = new[]
                {
                    new Dictionary<string, object>
                    {
                        ["exchangeType"] = 1,
                        ["tokens"] = _symbolTokens.Values.ToArray()
                    }
                }
            }
        };

        var json = JsonSerializer.Serialize(subscribeMsg);
        var bytes = Encoding.UTF8.GetBytes(json);
        await _webSocket!.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);

        _logger.LogInformation("Subscribed to {Count} symbols: {Symbols}",
            _symbolTokens.Count, string.Join(", ", _symbolTokens.Keys));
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

            var now = DateTime.Now; // IST

            // Update cache with latest price
            await _cacheService.SetAsync($"price:{symbol}", ltp, TimeSpan.FromMinutes(5));

            // Broadcast tick to dashboard
            await _eventBroadcaster.BroadcastTickAsync(symbol, new
            {
                Symbol = symbol,
                Price = ltp,
                Volume = volume,
                Timestamp = now
            });

            // Feed to candle builders
            if (_candleBuilders.TryGetValue(symbol, out var builder))
            {
                var completedCandles = builder.AddTick(ltp, volume, now);

                foreach (var candle in completedCandles)
                {
                    await OnCandleCompletedAsync(symbol, candle);
                }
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
    /// Called when a candle closes. Stores in SQL + Redis and triggers signal engine on 15-min close.
    /// </summary>
    private async Task OnCandleCompletedAsync(string symbol, CompletedCandle completed)
    {
        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var symbolEntity = await unitOfWork.SymbolRepository.GetByCodeAsync(symbol);
        if (symbolEntity == null) return;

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
        await unitOfWork.SaveChangesAsync();

        _logger.LogDebug("{Symbol} {TF} candle stored: O={O:F2} H={H:F2} L={L:F2} C={C:F2}",
            symbol, completed.TimeFrame, completed.Open, completed.High, completed.Low, completed.Close);

        // Trigger signal generation on 15-min candle close
        if (completed.TimeFrame == TimeFrame.FifteenMinute)
        {
            await TriggerSignalGenerationAsync(scope.ServiceProvider, symbol, symbolEntity.Id);
        }
    }

    /// <summary>
    /// THE KEY INTEGRATION: Triggers signal engine when 15-min candle closes.
    /// Gets last 50 candles from DB, builds context, runs all setups.
    /// </summary>
    private async Task TriggerSignalGenerationAsync(IServiceProvider sp, string symbolCode, long symbolId)
    {
        try
        {
            var signalEngine = sp.GetRequiredService<ISignalEngine>();
            var unitOfWork = sp.GetRequiredService<IUnitOfWork>();

            // Get last 50 15-min candles for setup evaluation
            var candles = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbolCode, TimeFrame.FifteenMinute, 50);

            if (candles.Count < 5) return;

            // Get today's DailyData (prepared by DailyDataFetcherJob)
            var dailyData = await _cacheService.GetDailyDataAsync(symbolCode);
            if (dailyData == null)
            {
                dailyData = await unitOfWork.DailyDataRepository.GetLatestAsync(symbolCode);
            }
            if (dailyData == null)
            {
                _logger.LogDebug("No DailyData for {Symbol}, skipping signal generation", symbolCode);
                return;
            }

            // Build market context
            var regime = await _cacheService.GetRegimeAsync(symbolCode) ?? MarketRegime.Choppy;
            var vix = await _cacheService.GetVIXAsync() ?? 20m;
            var today = DateTime.Now;

            var context = new MarketContext
            {
                Symbol = symbolCode,
                CurrentDay = today.DayOfWeek,
                CurrentTime = today.TimeOfDay,
                IsExpiryDay = today.DayOfWeek == DayOfWeek.Thursday,
                IsMonthlyExpiry = IsLastThursday(today),
                IsQuarterlyExpiry = IsQuarterlyExpiry(today),
                VIX = vix,
                ATR = dailyData.ATR14,
                ADX = dailyData.ADX14,
                RSI = dailyData.RSI14,
                VWAP = dailyData.VWAP,
                CurrentPrice = candles.Last().Close,
                Regime = regime,
                TradesToday = 0,
                HasActiveTrade = false
            };

            // Run signal engine
            var result = await signalEngine.GenerateSignalsAsync(symbolCode, candles, dailyData, context);

            if (result.HasSignals && result.BestSignal != null)
            {
                _logger.LogInformation("SIGNAL: {Symbol} {Setup} {Type} @ {Price} (Score: {Score}%)",
                    symbolCode, result.BestSignal.Setup, result.BestSignal.SignalType,
                    result.BestSignal.EntryPrice, result.BestSignal.ProbabilityScore);
            }

            // Broadcast market context to dashboard
            await _eventBroadcaster.BroadcastMarketContextAsync(new
            {
                Symbol = symbolCode,
                Regime = regime.ToString(),
                VIX = vix,
                ADX = dailyData.ADX14,
                ATR = dailyData.ATR14,
                IsExpiryDay = context.IsExpiryDay,
                TradesToday = 0
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in signal generation for {Symbol}", symbolCode);
        }
    }

    private static bool IsLastThursday(DateTime date)
    {
        if (date.DayOfWeek != DayOfWeek.Thursday) return false;
        var lastDay = new DateTime(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
        while (lastDay.DayOfWeek != DayOfWeek.Thursday) lastDay = lastDay.AddDays(-1);
        return date.Date == lastDay.Date;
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

    public MultiTimeframeCandleBuilder(string symbol)
    {
        _symbol = symbol;
        _builders = new()
        {
            { TimeFrame.OneMinute, new SingleCandleBuilder(TimeFrame.OneMinute, 1) },
            { TimeFrame.FiveMinute, new SingleCandleBuilder(TimeFrame.FiveMinute, 5) },
            { TimeFrame.FifteenMinute, new SingleCandleBuilder(TimeFrame.FifteenMinute, 15) }
        };
    }

    public List<CompletedCandle> AddTick(decimal price, decimal volume, DateTime timestamp)
    {
        var completed = new List<CompletedCandle>();
        foreach (var (_, builder) in _builders)
        {
            var candle = builder.AddTick(price, volume, timestamp);
            if (candle != null) completed.Add(candle);
        }
        return completed;
    }
}

internal class SingleCandleBuilder
{
    private readonly TimeFrame _timeFrame;
    private readonly int _intervalMinutes;
    private DateTime _periodStart;
    private decimal _open, _high, _low, _close, _volume;
    private bool _hasData;

    public SingleCandleBuilder(TimeFrame timeFrame, int intervalMinutes)
    {
        _timeFrame = timeFrame;
        _intervalMinutes = intervalMinutes;
    }

    public CompletedCandle? AddTick(decimal price, decimal volume, DateTime timestamp)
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

        if (!_hasData)
        {
            _periodStart = periodStart;
            _open = _high = _low = _close = price;
            _volume = volume;
            _hasData = true;
        }
        else
        {
            _high = Math.Max(_high, price);
            _low = Math.Min(_low, price);
            _close = price;
            _volume += volume;
        }

        return completed;
    }

    private DateTime GetPeriodStart(DateTime ts)
    {
        var mins = (ts.Minute / _intervalMinutes) * _intervalMinutes;
        return new DateTime(ts.Year, ts.Month, ts.Day, ts.Hour, mins, 0, ts.Kind);
    }
}
