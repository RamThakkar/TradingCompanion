namespace TradingCompanion.API.Hubs.Models
{
    /// <summary>
    /// Signal data sent to the dashboard
    /// </summary>
    public class SignalHubModel
    {
        public int Setup { get; set; }
        public int SignalType { get; set; }  // 0 = Buy Call, 1 = Buy Put, 2 = No Trade
        public decimal EntryPrice { get; set; }
        public decimal StopLoss { get; set; }
        public decimal Target1 { get; set; }
        public decimal Target2 { get; set; }
        public decimal RiskRewardRatio { get; set; }
        public decimal ConfidenceScore { get; set; }
        public string? Reason { get; set; }
        public DateTime GeneratedAt { get; set; }
    }

    /// <summary>
    /// Tick data sent to the dashboard
    /// </summary>
    public class TickHubModel
    {
        public string? Symbol { get; set; }
        public decimal Price { get; set; }
        public decimal High { get; set; }
        public decimal Low { get; set; }
        public decimal Open { get; set; }
        public decimal Volume { get; set; }
        public DateTime Timestamp { get; set; }
    }

    /// <summary>
    /// Market context sent to the dashboard
    /// </summary>
    public class MarketContextHubModel
    {
        public string? Regime { get; set; }
        public decimal VIX { get; set; }
        public decimal ADX { get; set; }
        public decimal ATR { get; set; }
        public bool IsExpiryDay { get; set; }
        public int TradesToday { get; set; }
    }

    /// <summary>
    /// Setup status sent to the dashboard
    /// </summary>
    public class SetupHubModel
    {
        public int SetupId { get; set; }
        public int Score { get; set; }
        public int Direction { get; set; }  // 0 = Long, 1 = Short
        public bool IsActive { get; set; }
    }
}