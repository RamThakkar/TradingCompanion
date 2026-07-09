using Microsoft.AspNetCore.SignalR;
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

public class AngelOneWebSocketService : BackgroundService
{
    private readonly ILogger<AngelOneWebSocketService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IRedisCacheService _cacheService;
    private readonly AngelOneAuthService _authService;
    private readonly IEventBroadcaster _eventBroadcaster;
    private ClientWebSocket? _webSocket;
    private readonly string _feedToken;
    private readonly string _clientCode;
    private readonly List<string> _symbols = new() { "NIFTY", "BANKNIFTY", "SENSEX" };
    private readonly Dictionary<string, decimal> _currentPrices = new();
    private readonly Dictionary<string, CandleBuilder> _candleBuilders = new();
    private bool _isConnected;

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
        _feedToken = configuration["AngelOne:FeedToken"] ?? string.Empty;
        _clientCode = configuration["AngelOne:ClientCode"] ?? string.Empty;

        foreach (var symbol in _symbols)
        {
            _candleBuilders[symbol] = new CandleBuilder(symbol);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await _authService.AuthenticateAsync())
        {
            _logger.LogError("❌ Initial authentication failed. Retrying in 30 seconds...");
            await Task.Delay(30000, stoppingToken);
            return;
        }

        var feedToken = _authService.GetFeedToken();
        var jwtToken = _authService.GetJwtToken();

        _logger.LogInformation($"✅ FeedToken obtained: {feedToken.Substring(0, 10)}...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAndSubscribeAsync(stoppingToken, feedToken, jwtToken);
                await ProcessMessagesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "WebSocket connection error. Reconnecting in 5 seconds...");
                await Task.Delay(5000, stoppingToken);

                await _authService.RefreshAuthenticationAsync();
                feedToken = _authService.GetFeedToken();
                jwtToken = _authService.GetJwtToken();
            }
        }
    }

    private async Task ConnectAndSubscribeAsync(CancellationToken cancellationToken, string feedToken, string jwtToken)
    {
        _webSocket = new ClientWebSocket();
        var uri = new Uri("wss://ws.angelone.in:443/NestHtml5Mobile/socket/");

        await _webSocket.ConnectAsync(uri, cancellationToken);
        _isConnected = true;
        _logger.LogInformation("✅ Connected to Angel One WebSocket");

        var totpCode = _authService.GenerateTOTP();
        _logger.LogInformation($"🔐 TOTP generated: {totpCode}");

        var loginMessage = JsonSerializer.Serialize(new
        {
            type = "login",
            feedToken = feedToken,
            clientCode = _clientCode,
            jwtToken = jwtToken,
            symbols = _symbols
        });

        await SendMessageAsync(loginMessage, cancellationToken);
        _logger.LogInformation("📤 Login message sent with dynamic FeedToken");
    }

    private async Task ProcessMessagesAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];

        while (_webSocket != null && _webSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                var result = await _webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    _logger.LogWarning("WebSocket connection closed by server");
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                    await ProcessTickDataAsync(message);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing WebSocket message");
            }
        }
    }

    private async Task ProcessTickDataAsync(string message)
    {
        try
        {
            var tickData = JsonSerializer.Deserialize<TickData>(message);
            if (tickData == null) return;

            var symbol = tickData.Symbol;

            _currentPrices[symbol] = tickData.LastPrice;

            var candleBuilder = _candleBuilders[symbol];
            candleBuilder.AddTick(tickData);

            if (candleBuilder.IsCandleClosed)
            {
                var candle = candleBuilder.GetCandle();
                await StoreCandleAsync(symbol, candle);
                candleBuilder.ResetCandle();
            }

            await BroadcastTickAsync(tickData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing tick data");
        }
    }

    private async Task StoreCandleAsync(string symbol, CandleData candle)
    {
        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var symbolEntity = await unitOfWork.SymbolRepository.GetByCodeAsync(symbol);
        if (symbolEntity == null) return;

        var candleEntity = new Candle
        {
            SymbolId = symbolEntity.Id,
            TimeFrame = candle.TimeFrame,
            Timestamp = candle.Timestamp,
            Open = candle.Open,
            High = candle.High,
            Low = candle.Low,
            Close = candle.Close,
            Volume = candle.Volume,
            CreatedAt = DateTime.UtcNow
        };

        await unitOfWork.CandleRepository.AddAsync(candleEntity);
        await unitOfWork.SaveChangesAsync();

        await _cacheService.SetCandlesAsync(symbol, candle.TimeFrame, new List<Candle> { candleEntity });
    }

    private async Task BroadcastTickAsync(TickData tick)
    {
        await _eventBroadcaster.BroadcastTickAsync(tick.Symbol, new
        {
            Symbol = tick.Symbol,
            Price = tick.LastPrice,
            High = tick.High,
            Low = tick.Low,
            Open = tick.Open,
            Volume = tick.Volume,
            Timestamp = tick.Timestamp
        });
    }

    // ✅ FIXED: Using _eventBroadcaster instead of _hubContext
    private async Task BroadcastSignalAsync(string symbol, object signal)
    {
        await _eventBroadcaster.BroadcastSignalAsync(symbol, signal);
    }

    private async Task SendMessageAsync(string message, CancellationToken cancellationToken)
    {
        if (_webSocket == null || _webSocket.State != WebSocketState.Open) return;

        var bytes = Encoding.UTF8.GetBytes(message);
        await _webSocket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_webSocket != null && _webSocket.State == WebSocketState.Open)
        {
            await _webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stopping", cancellationToken);
            _webSocket.Dispose();
        }
        await base.StopAsync(cancellationToken);
    }
}

public class TickData
{
    public string Symbol { get; set; } = string.Empty;
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal LastPrice { get; set; }
    public decimal Volume { get; set; }
    public DateTime Timestamp { get; set; }
    public decimal Bid { get; set; }
    public decimal Ask { get; set; }
}

public class CandleData
{
    public string Symbol { get; set; } = string.Empty;
    public TimeFrame TimeFrame { get; set; }
    public DateTime Timestamp { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Volume { get; set; }
}

public class CandleBuilder
{
    private readonly string _symbol;
    private readonly List<TickData> _ticks = new();
    private DateTime _currentCandleTime;
    private bool _isInitialized;
    private CandleData _currentCandle = null!;

    public bool IsCandleClosed { get; private set; }

    public CandleBuilder(string symbol)
    {
        _symbol = symbol;
    }

    public void AddTick(TickData tick)
    {
        if (!_isInitialized)
        {
            InitializeCandle(tick);
            _isInitialized = true;
            return;
        }

        var candleTime = GetCandleTime(tick.Timestamp);

        if (candleTime != _currentCandleTime)
        {
            IsCandleClosed = true;
            _currentCandle.Close = _ticks.Last().LastPrice;
            InitializeCandle(tick);
        }
        else
        {
            _currentCandle.High = Math.Max(_currentCandle.High, tick.LastPrice);
            _currentCandle.Low = Math.Min(_currentCandle.Low, tick.LastPrice);
            _currentCandle.Volume += tick.Volume;
            _ticks.Add(tick);
            IsCandleClosed = false;
        }
    }

    public CandleData GetCandle()
    {
        return _currentCandle;
    }

    public void ResetCandle()
    {
        IsCandleClosed = false;
    }

    private void InitializeCandle(TickData tick)
    {
        _ticks.Clear();
        _ticks.Add(tick);

        _currentCandleTime = GetCandleTime(tick.Timestamp);

        _currentCandle = new CandleData
        {
            Symbol = _symbol,
            TimeFrame = TimeFrame.FifteenMinute,
            Timestamp = _currentCandleTime,
            Open = tick.LastPrice,
            High = tick.LastPrice,
            Low = tick.LastPrice,
            Close = tick.LastPrice,
            Volume = tick.Volume
        };
    }

    private DateTime GetCandleTime(DateTime timestamp)
    {
        var minutes = (timestamp.Minute / 15) * 15;
        return new DateTime(timestamp.Year, timestamp.Month, timestamp.Day, timestamp.Hour, minutes, 0);
    }
}
