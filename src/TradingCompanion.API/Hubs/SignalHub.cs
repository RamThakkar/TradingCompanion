using Microsoft.AspNetCore.SignalR;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Hubs;

/// <summary>
/// SignalR Hub for real-time communication between server and dashboard.
/// Clients subscribe to symbol groups and receive live ticks, signals, and context updates.
/// </summary>
public class SignalHub : Hub
{
    private readonly ILogger<SignalHub> _logger;
    private readonly IRedisCacheService _cacheService;

    public SignalHub(
        ILogger<SignalHub> logger,
        IRedisCacheService cacheService)
    {
        _logger = logger;
        _cacheService = cacheService;
    }

    /// <summary>
    /// Client subscribes to receive signals for a specific symbol
    /// </summary>
    public async Task SubscribeToSymbol(string symbol)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, symbol.ToUpper());
        _logger.LogInformation("Client {ConnectionId} subscribed to {Symbol}",
            Context.ConnectionId, symbol);

        await Clients.Caller.SendAsync("SubscriptionConfirmed", new
        {
            Symbol = symbol.ToUpper(),
            Message = $"Subscribed to {symbol} signals"
        });
    }

    /// <summary>
    /// Client unsubscribes from a symbol
    /// </summary>
    public async Task UnsubscribeFromSymbol(string symbol)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, symbol.ToUpper());
        _logger.LogInformation("Client {ConnectionId} unsubscribed from {Symbol}",
            Context.ConnectionId, symbol);
    }

    /// <summary>
    /// Client requests recent signals (called on connect).
    /// Returns cached signals for the default symbol (NIFTY).
    /// </summary>
    public async Task GetRecentSignals()
    {
        try
        {
            // Try to get cached signals for NIFTY (default)
            var signals = await _cacheService.GetSignalsAsync("NIFTY");

            if (signals.Any())
            {
                await Clients.Caller.SendAsync("ReceiveSignals", signals);
                _logger.LogDebug("Sent {Count} cached signals to client {ConnectionId}",
                    signals.Count, Context.ConnectionId);
            }

            // Also send current market context if available
            var context = await _cacheService.GetMarketContextAsync("NIFTY");
            if (context != null)
            {
                await Clients.Caller.SendAsync("MarketContext", context);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting recent signals for client {ConnectionId}",
                Context.ConnectionId);
        }
    }

    /// <summary>
    /// Client requests signals for a specific symbol
    /// </summary>
    public async Task GetSignalsForSymbol(string symbol)
    {
        try
        {
            var signals = await _cacheService.GetSignalsAsync(symbol.ToUpper());
            await Clients.Caller.SendAsync("ReceiveSignals", signals);

            var context = await _cacheService.GetMarketContextAsync(symbol.ToUpper());
            if (context != null)
            {
                await Clients.Caller.SendAsync("MarketContext", context);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting signals for {Symbol}", symbol);
        }
    }

    /// <summary>
    /// Ping to check connection health
    /// </summary>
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
        {
            _logger.LogError(exception, "Client disconnected with error: {ConnectionId}",
                Context.ConnectionId);
        }
        else
        {
            _logger.LogInformation("Client disconnected: {ConnectionId}", Context.ConnectionId);
        }
        await base.OnDisconnectedAsync(exception);
    }
}
