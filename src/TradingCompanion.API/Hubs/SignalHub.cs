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
                // Send cached signals
                var signals = await _cacheService.GetSignalsAsync(symbol);
                if (signals.Any())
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
                    await Clients.Caller.SendAsync("TickUpdate", new
                    {
                        Symbol = symbol,
                        Price = price,
                        Timestamp = DateTime.UtcNow
                    });
                }

                // Send cached market context
                var context = await _cacheService.GetMarketContextAsync(symbol);
                if (context != null)
                {
                    await Clients.Caller.SendAsync("MarketContext", new
                    {
                        Symbol = symbol,
                        Regime = context.Regime.ToString(),
                        context.VIX,
                        context.ADX,
                        context.ATR,
                        context.IsExpiryDay,
                        context.TradesToday
                    });
                }
            }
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
                await Clients.Caller.SendAsync("TickUpdate", new
                {
                    Symbol = sym,
                    Price = price2,
                    Timestamp = DateTime.UtcNow
                });
            }

            var context2 = await _cacheService.GetMarketContextAsync(sym);
            if (context2 != null)
            {
                await Clients.Caller.SendAsync("MarketContext", new
                {
                    Symbol = sym,
                    Regime = context2.Regime.ToString(),
                    context2.VIX,
                    context2.ADX,
                    context2.ATR,
                    context2.IsExpiryDay,
                    context2.TradesToday
                });
            }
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
}
