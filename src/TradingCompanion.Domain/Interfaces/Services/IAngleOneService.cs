using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Services;

/// <summary>
/// Service for Angel One API operations
/// </summary>
public interface IAngleOneService
{
    Task<bool> LoginAsync();
    Task<bool> LogoutAsync();
    Task<bool> IsConnectedAsync();

    Task<TickData?> GetLtpAsync(string symbolToken);
    Task<TickData?> GetTickAsync(string symbolToken);

    Task<IReadOnlyList<Candle>> GetHistoricalCandlesAsync(
        string symbolToken,
        string timeframe,
        DateTime fromDate,
        DateTime toDate);

    Task SubscribeToSymbolsAsync(IEnumerable<string> symbolTokens);
    Task UnsubscribeFromSymbolsAsync(IEnumerable<string> symbolTokens);

    event EventHandler<TickData>? OnTickReceived;
    event EventHandler<string>? OnDisconnected;
    event EventHandler<string>? OnReconnected;

    Task PlaceOrderAsync(OrderRequest order);
}

/// <summary>
/// Tick data model from Angel One
/// </summary>
public class TickData
{
    public string Symbol { get; set; } = string.Empty;
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public decimal Bid { get; set; }
    public decimal Ask { get; set; }
    public decimal LastPrice { get; set; }
    public decimal Volume { get; set; }
    public DateTime Timestamp { get; set; }
}

/// <summary>
/// Order request model
/// </summary>
public class OrderRequest
{
    public string Symbol { get; set; } = string.Empty;
    public string OrderType { get; set; } = "MARKET";
    public string Direction { get; set; } = "BUY";
    public int Quantity { get; set; }
    public decimal? Price { get; set; }
    public decimal? StopLoss { get; set; }
    public decimal? Target { get; set; }
}