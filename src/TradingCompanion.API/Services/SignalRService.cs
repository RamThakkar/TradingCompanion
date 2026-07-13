using Microsoft.AspNetCore.SignalR;
using TradingCompanion.API.Hubs;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Services;

/// <summary>
/// SignalR event broadcaster service
/// </summary>
public class SignalRService : IEventBroadcaster
{
    private readonly IHubContext<SignalHub> _hubContext;
    private readonly ILogger<SignalRService> _logger;

    public SignalRService(
        IHubContext<SignalHub> hubContext,
        ILogger<SignalRService> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task BroadcastTickAsync(string symbol, object tickData)
    {
        try
        {
            await _hubContext.Clients.Group(symbol).SendAsync("TickUpdate", tickData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting tick for {Symbol}", symbol);
        }
    }

    public async Task BroadcastSignalAsync(string symbol, object signalData)
    {
        try
        {
            // Send to symbol-specific group AND all connected clients
            // Group ensures targeted delivery; All ensures dashboard catches it
            // even if group subscription has a slight delay after reconnect
            await _hubContext.Clients.Group(symbol).SendAsync("NewSignal", signalData);
            await _hubContext.Clients.All.SendAsync("NewSignal", signalData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting signal for {Symbol}", symbol);
        }
    }

    public async Task BroadcastTradeUpdateAsync(object tradeData)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("TradeUpdate", tradeData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting trade update");
        }
    }

    public async Task BroadcastMarketContextAsync(object context)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("MarketContext", context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting market context");
        }
    }

    public async Task BroadcastSetupsAsync(object setups)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("SetupsUpdate", setups);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting setups");
        }
    }

    public async Task BroadcastPnLUpdateAsync(object pnlData)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("ReceivePnLUpdate", pnlData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting P&L update");
        }
    }

    public async Task BroadcastPreMoveAlertAsync(object alertData)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("ReceivePreMoveAlert", alertData);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error broadcasting pre-move alert");
        }
    }
}
