using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace TradingCompanion.API.Hubs
{
    /// <summary>
    /// SignalR Hub for real-time communication between server and dashboard
    /// </summary>
    public class SignalHub : Hub
    {
        private readonly ILogger<SignalHub> _logger;

        public SignalHub(ILogger<SignalHub> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Client subscribes to receive signals for a specific symbol
        /// </summary>
        public async Task SubscribeToSymbol(string symbol)
        {
            // Add client to a group based on symbol
            await Groups.AddToGroupAsync(Context.ConnectionId, symbol);
            _logger.LogInformation($"Client {Context.ConnectionId} subscribed to {symbol}");

            // Send a confirmation back
            await Clients.Caller.SendAsync("SubscriptionConfirmed", new
            {
                Symbol = symbol,
                Message = $"Subscribed to {symbol} signals"
            });
        }

        /// <summary>
        /// Client unsubscribes from a symbol
        /// </summary>
        public async Task UnsubscribeFromSymbol(string symbol)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, symbol);
            _logger.LogInformation($"Client {Context.ConnectionId} unsubscribed from {symbol}");
        }

        /// <summary>
        /// Broadcast a new signal to all clients subscribed to that symbol
        /// </summary>
        public async Task BroadcastSignal(string symbol, object signal)
        {
            await Clients.Group(symbol).SendAsync("NewSignal", signal);
        }

        /// <summary>
        /// Broadcast tick update to all clients
        /// </summary>
        public async Task BroadcastTick(object tick)
        {
            await Clients.All.SendAsync("TickUpdate", tick);
        }

        /// <summary>
        /// Broadcast market context to all clients
        /// </summary>
        public async Task BroadcastMarketContext(object context)
        {
            await Clients.All.SendAsync("MarketContext", context);
        }

        /// <summary>
        /// Broadcast active setups to all clients
        /// </summary>
        public async Task BroadcastSetups(object setups)
        {
            await Clients.All.SendAsync("SetupsUpdate", setups);
        }

        // ✅ ===== NEW: Broadcast Signal to Specific Symbol Group =====
        public async Task BroadcastSignalToGroup(string symbol, object signal)
        {
            await Clients.Group(symbol).SendAsync("NewSignal", signal);
        }

        // ✅ ===== NEW: Broadcast Tick to Specific Symbol Group =====
        public async Task BroadcastTickToGroup(string symbol, object tick)
        {
            await Clients.Group(symbol).SendAsync("TickUpdate", tick);
        }

        // ✅ ===== NEW: Broadcast Trade Update =====
        public async Task BroadcastTradeUpdate(object trade)
        {
            await Clients.All.SendAsync("TradeUpdate", trade);
        }

        /// <summary>
        /// Called when a client connects
        /// </summary>
        public override async Task OnConnectedAsync()
        {
            _logger.LogInformation($"Client connected: {Context.ConnectionId}");
            await base.OnConnectedAsync();
        }

        /// <summary>
        /// Called when a client disconnects
        /// </summary>
        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            if (exception != null)
            {
                _logger.LogError(exception, $"Client disconnected with error: {Context.ConnectionId}");
            }
            else
            {
                _logger.LogInformation($"Client disconnected: {Context.ConnectionId}");
            }
            await base.OnDisconnectedAsync(exception);
        }

        /// <summary>
        /// Ping to check connection health
        /// </summary>
        public async Task Ping()
        {
            await Clients.Caller.SendAsync("Pong", DateTime.UtcNow);
        }
    }
}
