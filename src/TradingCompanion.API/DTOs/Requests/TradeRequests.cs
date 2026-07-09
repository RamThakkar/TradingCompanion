namespace TradingCompanion.API.DTOs.Requests;

/// <summary>Request model for creating a new trade.</summary>
public class CreateTradeRequest
{
    public string Symbol { get; set; } = string.Empty;
    public string Direction { get; set; } = "Long";
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal Target1 { get; set; }
    public decimal Target2 { get; set; }
    public int Quantity { get; set; } = 1;
    public string? SetupUsed { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Request model for updating an existing trade.</summary>
public class UpdateTradeRequest
{
    public string? Status { get; set; }
    public decimal? ExitPrice { get; set; }
    public string? Notes { get; set; }
}
