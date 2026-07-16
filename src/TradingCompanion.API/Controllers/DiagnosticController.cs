using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Core.Engine;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Diagnostic API — test dashboard with dummy data outside market hours.
/// Call these endpoints to verify index.html displays everything correctly.
/// 
/// Usage:
///   POST https://sanra.click/api/diagnostic/simulate-engine-state
///   POST https://sanra.click/api/diagnostic/simulate-signal
///   POST https://sanra.click/api/diagnostic/simulate-tick
/// 
/// REMOVE or protect this controller before going to production multi-user.
/// </summary>
[Route("api/[controller]")]
[ApiController]
public class DiagnosticController : ControllerBase
{
    private readonly IEventBroadcaster _broadcaster;
    private readonly IRedisCacheService _cacheService;
    private readonly SignalTrackerService _trackerService;

    public DiagnosticController(
        IEventBroadcaster broadcaster,
        IRedisCacheService cacheService,
        SignalTrackerService trackerService)
    {
        _broadcaster = broadcaster;
        _cacheService = cacheService;
        _trackerService = trackerService;
    }

    /// <summary>
    /// Simulate a full engine state broadcast to test the Engine State Bar.
    /// Sends: Day Type, Compression, Active Setups, Status, Indicators.
    /// </summary>
    [HttpPost("simulate-engine-state")]
    public async Task<IActionResult> SimulateEngineState([FromBody] SimulateStateRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var dayType = req?.DayType ?? "TrendDay";
        var isCompressed = req?.IsCompressed ?? false;
        var isArmed = req?.IsArmed ?? false;

        await _broadcaster.BroadcastMarketContextAsync(new
        {
            Symbol = symbol,
            DailyBias = "bullish",
            HourlyStructure = "bullish",
            Min15Bias = "bullish",
            Min5Bias = "neutral",
            ADX = 24m,
            ATR = 38.5m,   // Intraday 5-min ATR
            RSI = 55m,
            EMA20 = 24100m,
            VWAP = 24050m,
            VIX = 13.5m,
            DayType = dayType,
            DayConfidence = 75,
            IsCompressed = isCompressed,
            IsArmed = isArmed,
            CompressionRangeHigh = isCompressed ? 24120m : 0m,
            CompressionRangeLow = isCompressed ? 24080m : 0m,
            CompressionScore = isArmed ? 100 : isCompressed ? 70 : 0,
            SignalsToday = req?.SignalsToday ?? 0,
            SetupORBActive = dayType == "TrendDay" || dayType == "VolatileEventDay",
            SetupCompressionActive = true,
            IsORBDisabled = false,
            IsCompressionDisabled = false,
            IsCooldown = req?.IsCooldown ?? false
        });

        return Ok(new { Message = $"Engine state broadcast: {dayType}, Compressed={isCompressed}, Armed={isArmed}" });
    }

    /// <summary>
    /// Simulate a signal to test the signal card rendering.
    /// </summary>
    [HttpPost("simulate-signal")]
    public async Task<IActionResult> SimulateSignal([FromBody] SimulateSignalRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var setup = req?.Setup ?? "Compression Breakout";
        var isBuyCall = req?.IsBuyCall ?? true;

        var signal = new Domain.Models.SignalResult
        {
            Symbol = symbol,
            SignalType = isBuyCall ? SignalType.BuyCall : SignalType.BuyPut,
            Setup = SetupType.Setup8_LunchBreakRange,
            SetupName = setup,
            EntryPrice = 24100m,
            StopLoss = 24060m,
            Target1 = 24160m,
            Target2 = 24220m,
            RiskRewardRatio = 2.5m,
            ConfidenceScore = 82,
            ProbabilityScore = 78,
            Reason = $"[SPEC] {setup} — test signal",
            GeneratedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            IsRecommended = true,
            Rank = 1,
            MarketContext = $"Day: TrendDay | R:R 2.5 | Vol ✓ | With trend"
        };

        await _broadcaster.BroadcastSignalAsync(symbol, signal);

        return Ok(new { Message = $"Signal broadcast: {setup} {(isBuyCall ? "BUY CALL" : "BUY PUT")} @ 24100" });
    }

    /// <summary>
    /// Simulate a tick update to test price display + change values.
    /// </summary>
    [HttpPost("simulate-tick")]
    public async Task<IActionResult> SimulateTick([FromBody] SimulateTickRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var price = req?.Price ?? 24100m;
        var change = req?.Change ?? 55.25m;
        var pct = req?.ChangePercent ?? 0.23m;

        await _broadcaster.BroadcastTickAsync(symbol, new
        {
            Symbol = symbol,
            Price = price,
            Change = change,
            ChangePercent = pct,
            Volume = 125000m,
            Timestamp = DateTime.Now
        });

        return Ok(new { Message = $"Tick broadcast: {symbol} @ {price} ({change:+0.00;-0.00} / {pct:+0.00;-0.00}%)" });
    }

    /// <summary>
    /// Simulate Movement Radar (compression state) to test the radar card.
    /// </summary>
    [HttpPost("simulate-radar")]
    public async Task<IActionResult> SimulateRadar([FromBody] SimulateRadarRequest? req = null)
    {
        var symbol = req?.Symbol ?? "NIFTY";
        var score = req?.Score ?? 65;
        var level = req?.Level ?? "Hot";

        await _broadcaster.BroadcastPreMoveAlertAsync(new
        {
            Symbol = symbol,
            Score = score,
            Level = level,
            Signals = new[] { "ATR contracting: 0.58", "Touches: 3H / 2L", "Volume declining" },
            DirectionHint = "Likely BULLISH (price above EMA)",
            ExpectedIn = "2-4 candles",
            ShouldAlert = score >= 40,
            RangeHigh = 24120m,
            RangeLow = 24080m,
            Timestamp = DateTime.UtcNow
        });

        return Ok(new { Message = $"Radar broadcast: Score={score}, Level={level}" });
    }

    /// <summary>
    /// Full test: Broadcasts tick + engine state + radar all at once.
    /// One-click test for the entire dashboard.
    /// </summary>
    [HttpPost("test-all")]
    public async Task<IActionResult> TestAll()
    {
        // Tick
        await _broadcaster.BroadcastTickAsync("NIFTY", new
        {
            Symbol = "NIFTY", Price = 24150.50m, Change = 72.30m,
            ChangePercent = 0.30m, Volume = 180000m, Timestamp = DateTime.Now
        });

        // Engine state
        await _broadcaster.BroadcastMarketContextAsync(new
        {
            Symbol = "NIFTY", DailyBias = "bullish", HourlyStructure = "bullish",
            Min15Bias = "bullish", Min5Bias = "neutral",
            ADX = 26m, ATR = 42.3m, RSI = 58m, EMA20 = 24080m, VWAP = 24020m, VIX = 14.2m,
            DayType = "TrendDay", DayConfidence = 80,
            IsCompressed = true, IsArmed = false,
            CompressionRangeHigh = 24180m, CompressionRangeLow = 24120m,
            CompressionScore = 70, SignalsToday = 1,
            SetupORBActive = true, SetupCompressionActive = true,
            IsORBDisabled = false, IsCompressionDisabled = false, IsCooldown = false
        });

        // Radar
        await _broadcaster.BroadcastPreMoveAlertAsync(new
        {
            Symbol = "NIFTY", Score = 55, Level = "Warm",
            Signals = new[] { "Compressing: 60pts range", "ATR ratio: 0.61" },
            DirectionHint = "Likely BULLISH (price above EMA)",
            ExpectedIn = "2-6 candles", ShouldAlert = true,
            RangeHigh = 24180m, RangeLow = 24120m, Timestamp = DateTime.UtcNow
        });

        return Ok(new
        {
            Message = "Full dashboard test broadcast sent",
            Check = "Open https://sanra.click and verify: Price=24150.50, Change=+72.30 (+0.30%), Day=Trend, Compression=Compressing, ATR=42.3, Radar=WARM(55)"
        });
    }
}

public class SimulateStateRequest
{
    public string? Symbol { get; set; }
    public string? DayType { get; set; }
    public bool IsCompressed { get; set; }
    public bool IsArmed { get; set; }
    public int SignalsToday { get; set; }
    public bool IsCooldown { get; set; }
}

public class SimulateSignalRequest
{
    public string? Symbol { get; set; }
    public string? Setup { get; set; }
    public bool IsBuyCall { get; set; } = true;
}

public class SimulateTickRequest
{
    public string? Symbol { get; set; }
    public decimal Price { get; set; }
    public decimal Change { get; set; }
    public decimal ChangePercent { get; set; }
}

public class SimulateRadarRequest
{
    public string? Symbol { get; set; }
    public int Score { get; set; }
    public string? Level { get; set; }
}
