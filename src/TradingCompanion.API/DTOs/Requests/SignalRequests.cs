namespace TradingCompanion.API.DTOs.Requests;

/// <summary>Request model for generating a test signal.</summary>
public class GenerateDummySignalRequest
{
    public string Symbol { get; set; } = "NIFTY";
    public string Direction { get; set; } = "Long";
}

/// <summary>Request model for force-generating signals.</summary>
public class GenerateSignalRequest
{
    public string Symbol { get; set; } = string.Empty;
    public int CandleCount { get; set; } = 50;
}
