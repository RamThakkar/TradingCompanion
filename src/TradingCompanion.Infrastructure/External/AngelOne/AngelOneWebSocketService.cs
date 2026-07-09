using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.AngelOne;

/// <summary>
/// Background service that connects to Angel One WebSocket, receives ticks,
/// builds multi-timeframe candles, and triggers signal generation on candle close.
/// </summary>
public class AngelOneWebSocketService : BackgroundService
{
    private readonly ILogger<AngelOneWebSocketService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRedisCacheService _cacheService;
    private readonly AngelOneAuthService _authService;
    private readonly IEventBroadcaster _eventBroadcaster;
    private readonly string _clientCode;

    private ClientWebSocket? _webSocket;
    private readonly List<string> _symbols = new() { "NIFTY", "BANKNIFTY", "SENSEX" };
    private readonly Dictionary<string, MultiTimeframeCandleBuilder> _candleBuilders = new();
    private int _reconnectAttempts = 0;
    private const int MaxReconnectAttempts = 10;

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
        _clientCode = configuration["AngelOne:ClientCode"] ?? string.Empty;

        // Initialize multi-timeframe candle builders for each symbol
        foreach (var symbol in _symbols)
        {
            _candleBuilders[symbol] = new MultiTimeframeCandleBuilder(symbol);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait a few seconds for the app to fully start
        await Task.Delay(3000, stoppingToken);

        _logger.LogInformation("AngelOne WebSocket Service starting...");

        if (!await _authService.AuthenticateAsync())
        {
            _logger.LogError("Initial authentication failed. Will retry in 30 seconds...");
            await Task.Delay(30000, stoppingToken);

            if (!await _authService.AuthenticateAsync())
            {
                _logger.LogError("Authentication failed again. WebSocket service will not start.");
                return;
            }
        }

        _logger.LogInformation("Authenticated with Angel One. Starting WebSocket connection...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndProcessAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("WebSocket service shutting down...");
                break;
            }
            catch (Exception ex)
            {
                _reconnectAttempts++;
                var delay = Math.Min(5000 * _reconnectAttempts, 60000); // Exponential backoff, max 60s

                _logger.LogError(ex,
                    "WebSocket error (attempt {Attempt}/{Max}). Reconnecting in {Delay}ms...",
                    _reconnectAttempts, MaxReconnectAttempts, delay);

                if (_reconnectAttempts >= MaxReconnectAttempts)
                {
                    _logger.LogError("Max reconnect attempts reached. Re-authenticating...");
                    await _authService.RefreshAuthenticationAsync();
                    _reconnectAttempts = 0;
                }

                await Task.Delay(delay, stoppingToken);
            }
        }
    }

    private async Task ConnectAndProcessAsync(CancellationToken cancellationToken)
    {
        var feedToken = _authService.GetFeedToken();
        var jwtToken = _authService.GetJwtToken();

        _webSocket = new ClientWebSocket();
        var uri = new Uri("wss://ws.angelone.in:443/NestHtml5Mobile/socket/");

        await _webSocket.ConnectAsync(uri, cancellationToken);
        _reconnectAttempts = 0; // Reset on successful connect
        _logger.LogInformation("Connected to Angel One WebSocket");

        // Send login/subscribe message
        var loginMessage = JsonSerializer.Serialize(new
        {
            type = "login",
            feedToken,
            clientCode = _clientCode,
            jwtToken,
            symbols = _symbols
        });
        await SendMessageAsync(loginMessage, cancellationToken);
        _logger.LogInformation("Login message sent. Subscribed to: {Symbols}", string.Join(", ", _symbols));

        // Process incoming messages
        await ProcessMessagesAsync(cancellationToken);
    }

    private async Task ProcessMessagesAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];

        while (_webSocket != null &&
               _webSocket.State == WebSocketState.Open &&
               !cancellationToken.IsCancellationRequested)
        {
            try
            {
                var result = await _webSocket.ReceiveAsync(
                    new ArraySegment<byte>(buffer), cancellationToken);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    _logger.LogWarning("WebSocket closed by server");
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    await ProcessTickAsync(message);
                }
            }
            catch (WebSocketException ex)
            {
                _logger.LogError(ex, "WebSocket receive error");
                break;
            }
        }
    }

    private async Task ProcessTickAsync(string message)
    {
        try
        {
            var tickData = JsonSerializer.Deserialize<AngelOneTickData>(message,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (tickData == null || string.IsNullOrEmpty(tickData.Symbol)) return;

            var symbol = tickData.Symbol;

            // Update current price in cache
            await _cacheService.SetAsync($"price:{symbol}", tickData.LastPrice, TimeSpan.FromMinutes(5));

            // Broadcast tick to dashboard
            await _eventBroadcaster.BroadcastTickAsync(symbol, new
            {
                Symbol = symbol,
                Price = tickData.LastPrice,
                High = tickData.High,
                Low = tickData.Low,
                Open = tickData.Open,
                Volume = tickData.Volume,
                Timestamp = tickData.Timestamp
            });

            // Feed tick to multi-timeframe candle builder
            if (_candleBuilders.TryGetValue(symbol, out var builder))
            {
                var completedCandles = builder.AddTick(tickData);

                // Process any completed candles
                foreach (var completed in completedCandles)
                {
                    await OnCandleCompletedAsync(symbol, completed);
                }
            }
        }
        catch (JsonException)
        {
            // Not a tick message (could be heartbeat, etc.) - ignore
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing tick");
        }
    }

    /// <summary>
    /// Called when a candle closes. This is the KEY integration point:
    /// candle close → store in DB → trigger signal generation.
    /// </summary>
    private async Task OnCandleCompletedAsync(string symbol, CompletedCandle completed)
    {
        _logger.LogDebug("Candle closed: {Symbol} {TimeFrame} at {Time} | O:{Open} H:{High} L:{Low} C:{Close}",
            symbol, completed.TimeFrame, completed.Timestamp,
            completed.Open, completed.High, completed.Low, completed.Close);

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        // 1. Get symbol entity
        var symbolEntity = await unitOfWork.SymbolRepository.GetByCodeAsync(symbol);
        if (symbolEntity == null) return;

        // 2. Store candle in database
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

        // 3. Trigger signal generation on 15-min candle close (primary timeframe)
        if (completed.TimeFrame == TimeFrame.FifteenMinute)
        {
            await TriggerSignalGenerationAsync(scope.ServiceProvider, symbol, symbolEntity.Id);
        }
    }

    /// <summary>
    /// Triggers the signal engine when a 15-min candle completes.
    /// This is the missing link that connects data flow to signal generation.
    /// </summary>
    private async Task TriggerSignalGenerationAsync(
        IServiceProvider serviceProvider, string symbolCode, long symbolId)
    {
        try
        {
            var signalEngine = serviceProvider.GetRequiredService<ISignalEngine>();
            var unitOfWork = serviceProvider.GetRequiredService<IUnitOfWork>();

            // Get last 50 candles for analysis
            var candles = await unitOfWork.CandleRepository.GetLatestCandlesAsync(
                symbolCode, TimeFrame.FifteenMinute, 50);

            if (candles.Count < 5)
            {
                _logger.LogDebug("Not enough candles for {Symbol} to generate signals", symbolCode);
                return;
            }

            // Get daily data
            var dailyData = await unitOfWork.DailyDataRepository.GetLatestAsync(symbolCode);
            if (dailyData == null)
            {
                _logger.LogDebug("No daily data for {Symbol}, using defaults", symbolCode);
                dailyData = CreateDefaultDailyData(candles, symbolId);
            }

            // Build market context
            var context = await BuildMarketContextAsync(symbolCode, candles, dailyData);

            // Generate signals
            var result = await signalEngine.GenerateSignalsAsync(symbolCode, candles, dailyData, context);

            if (result.HasSignals)
            {
                _logger.LogInformation(
                    "Signal generated for {Symbol}: {Setup} ({Type}) - Score: {Score}%",
                    symbolCode, result.BestSignal!.Setup, result.BestSignal.SignalType,
                    result.BestSignal.ProbabilityScore);
            }

            // Broadcast market context update
            await _eventBroadcaster.BroadcastMarketContextAsync(new
            {
                Symbol = symbolCode,
                context.Regime,
                context.VIX,
                context.ADX,
                context.ATR,
                context.IsExpiryDay,
                context.TradesToday
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error triggering signal generation for {Symbol}", symbolCode);
        }
    }

    private async Task<MarketContext> BuildMarketContextAsync(
        string symbolCode, IReadOnlyList<Candle> candles, DailyData dailyData)
    {
        var regime = await _cacheService.GetRegimeAsync(symbolCode) ?? MarketRegime.Choppy;
        var vix = await _cacheService.GetVIXAsync() ?? 20m;
        var today = DateTime.Now;

        return new MarketContext
        {
            Symbol = symbolCode,
            CurrentDay = today.DayOfWeek,
            IsExpiryDay = today.DayOfWeek == DayOfWeek.Thursday, // Weekly expiry
            IsMonthlyExpiry = IsLastThursday(today),
            IsQuarterlyExpiry = IsQuarterlyExpiry(today),
            IsEventDay = false,
            VIX = vix,
            ATR = dailyData.ATR14,
            ADX = dailyData.ADX14,
            RSI = dailyData.RSI14,
            VWAP = dailyData.VWAP,
            CurrentPrice = candles.Last().Close,
            Regime = regime,
            TradesToday = 0,
            DailyPnlPoints = 0,
            HasActiveTrade = false
        };
    }

    private static DailyData CreateDefaultDailyData(IReadOnlyList<Candle> candles, long symbolId)
    {
        var todayCandles = candles.Where(c => c.Timestamp.Date == DateTime.UtcNow.Date).ToList();
        if (!todayCandles.Any()) todayCandles = candles.TakeLast(10).ToList();

        return new DailyData
        {
            SymbolId = symbolId,
            Date = DateTime.UtcNow.Date,
            Open = todayCandles.First().Open,
            High = todayCandles.Max(c => c.High),
            Low = todayCandles.Min(c => c.Low),
            Close = todayCandles.Last().Close,
            Volume = todayCandles.Sum(c => c.Volume),
            PDH = todayCandles.Max(c => c.High),
            PDL = todayCandles.Min(c => c.Low),
            PDO = todayCandles.First().Open,
            PDC = todayCandles.Last().Close,
            EMA20 = todayCandles.Average(c => c.Close),
            ATR14 = todayCandles.Average(c => c.Range),
            ADX14 = 25,
            RSI14 = 50,
            VWAP = todayCandles.Sum(c => c.Close * c.Volume) /
                   Math.Max(1, todayCandles.Sum(c => c.Volume))
        };
    }

    private static bool IsLastThursday(DateTime date)
    {
        if (date.DayOfWeek != DayOfWeek.Thursday) return false;
        var lastDay = new DateTime(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
        var lastThursday = lastDay;
        while (lastThursday.DayOfWeek != DayOfWeek.Thursday)
            lastThursday = lastThursday.AddDays(-1);
        return date.Date == lastThursday.Date;
    }

    private static bool IsQuarterlyExpiry(DateTime date)
    {
        return IsLastThursday(date) && (date.Month == 3 || date.Month == 6 || date.Month == 9 || date.Month == 12);
    }

    private async Task SendMessageAsync(string message, CancellationToken cancellationToken)
    {
        if (_webSocket == null || _webSocket.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(message);
        await _webSocket.SendAsync(
            new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_webSocket != null && _webSocket.State == WebSocketState.Open)
        {
            await _webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stopping", cancellationToken);
            _webSocket.Dispose();
        }
        _logger.LogInformation("AngelOne WebSocket Service stopped");
        await base.StopAsync(cancellationToken);
    }
}

// ===== INTERNAL MODELS =====

/// <summary>
/// Tick data as received from Angel One WebSocket (internal to infrastructure)
/// </summary>
internal class AngelOneTickData
{
    public string Symbol { get; set; } = string.Empty;
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal LastPrice { get; set; }
    public decimal Volume { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Represents a completed candle ready to be stored
/// </summary>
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

/// <summary>
/// Builds candles for multiple timeframes (1min, 5min, 15min) from ticks.
/// </summary>
internal class MultiTimeframeCandleBuilder
{
    private readonly string _symbol;
    private readonly Dictionary<TimeFrame, SingleCandleBuilder> _builders;

    public MultiTimeframeCandleBuilder(string symbol)
    {
        _symbol = symbol;
        _builders = new Dictionary<TimeFrame, SingleCandleBuilder>
        {
            { TimeFrame.OneMinute, new SingleCandleBuilder(TimeFrame.OneMinute, 1) },
            { TimeFrame.FiveMinute, new SingleCandleBuilder(TimeFrame.FiveMinute, 5) },
            { TimeFrame.FifteenMinute, new SingleCandleBuilder(TimeFrame.FifteenMinute, 15) }
        };
    }

    /// <summary>
    /// Add a tick and return any candles that completed as a result.
    /// </summary>
    public List<CompletedCandle> AddTick(AngelOneTickData tick)
    {
        var completed = new List<CompletedCandle>();

        foreach (var (timeFrame, builder) in _builders)
        {
            var candle = builder.AddTick(tick.LastPrice, tick.Volume, tick.Timestamp);
            if (candle != null)
            {
                completed.Add(candle);
            }
        }

        return completed;
    }
}

/// <summary>
/// Builds a single candle for one specific timeframe.
/// </summary>
internal class SingleCandleBuilder
{
    private readonly TimeFrame _timeFrame;
    private readonly int _intervalMinutes;

    private DateTime _currentPeriodStart;
    private decimal _open;
    private decimal _high;
    private decimal _low;
    private decimal _close;
    private decimal _volume;
    private bool _hasData;

    public SingleCandleBuilder(TimeFrame timeFrame, int intervalMinutes)
    {
        _timeFrame = timeFrame;
        _intervalMinutes = intervalMinutes;
    }

    /// <summary>
    /// Add a tick price. Returns a CompletedCandle if the current period has ended.
    /// </summary>
    public CompletedCandle? AddTick(decimal price, decimal volume, DateTime timestamp)
    {
        var periodStart = GetPeriodStart(timestamp);
        CompletedCandle? completed = null;

        // Check if we've moved to a new period
        if (_hasData && periodStart != _currentPeriodStart)
        {
            // The previous candle is complete
            completed = new CompletedCandle
            {
                TimeFrame = _timeFrame,
                Timestamp = _currentPeriodStart,
                Open = _open,
                High = _high,
                Low = _low,
                Close = _close,
                Volume = _volume
            };

            // Start fresh for new period
            _hasData = false;
        }

        // Update current candle
        if (!_hasData)
        {
            _currentPeriodStart = periodStart;
            _open = price;
            _high = price;
            _low = price;
            _close = price;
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

    private DateTime GetPeriodStart(DateTime timestamp)
    {
        var minutes = (timestamp.Minute / _intervalMinutes) * _intervalMinutes;
        return new DateTime(timestamp.Year, timestamp.Month, timestamp.Day,
            timestamp.Hour, minutes, 0, timestamp.Kind);
    }
}
