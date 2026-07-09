using Microsoft.AspNetCore.SignalR;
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

    private static readonly string[] AllSymbols = { "NIFTY", "BANKNIFTY", "SENSEX" };

    public SignalHub(
        ILogger<SignalHub> logger,
        IRedisCacheService cacheService)
    {
        _logger = logger;
        _cacheService = cacheService;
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

                // Send cached price
                var price = await _cacheService.GetAsync<decimal>($"price:{symbol}");
                if (price.HasValue && price.Value > 0)
                {
                    await Clients.Caller.SendAsync("TickUpdate", new
                    {
                        Symbol = symbol,
                        Price = price.Value,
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

            var price = await _cacheService.GetAsync<decimal>($"price:{sym}");
            if (price.HasValue && price.Value > 0)
            {
                await Clients.Caller.SendAsync("TickUpdate", new
                {
                    Symbol = sym,
                    Price = price.Value,
                    Timestamp = DateTime.UtcNow
                });
            }

            var context = await _cacheService.GetMarketContextAsync(sym);
            if (context != null)
            {
                await Clients.Caller.SendAsync("MarketContext", new
                {
                    Symbol = sym,
                    Regime = context.Regime.ToString(),
                    context.VIX,
                    context.ADX,
                    context.ATR,
                    context.IsExpiryDay,
                    context.TradesToday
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
