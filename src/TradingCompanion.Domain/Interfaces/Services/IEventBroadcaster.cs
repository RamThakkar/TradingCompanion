namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Interface for broadcasting events to clients via SignalR
/// </summary>
public interface IEventBroadcaster
{
    Task BroadcastTickAsync(string symbol, object tickData);
    Task BroadcastSignalAsync(string symbol, object signalData);
    Task BroadcastTradeUpdateAsync(object tradeData);
    Task BroadcastMarketContextAsync(object context);
    Task BroadcastSetupsAsync(object setups);
    Task BroadcastPnLUpdateAsync(object pnlData);
    Task BroadcastPreMoveAlertAsync(object alertData);
}
