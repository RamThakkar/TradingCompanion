using Microsoft.AspNetCore.Mvc;
using TradingCompanion.API.DTOs.Requests;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;
using TradingCompanion.Domain.Models;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for trading signal operations.
/// </summary>
[Route("api/[controller]")]
public class SignalController : BaseApiController
{
    private readonly ISignalEngine _signalEngine;
    private readonly ICrashDetectionEngine _crashDetectionEngine;
    private readonly IRedisCacheService _cacheService;
    private readonly IEventBroadcaster _eventBroadcaster;

    public SignalController(
        ISignalEngine signalEngine,
        ICrashDetectionEngine crashDetectionEngine,
        IRedisCacheService cacheService,
        IEventBroadcaster eventBroadcaster)
    {
        _signalEngine = signalEngine;
        _crashDetectionEngine = crashDetectionEngine;
        _cacheService = cacheService;
        _eventBroadcaster = eventBroadcaster;
    }

    /// <summary>Get the best current signal for a symbol.</summary>
    [HttpGet("latest/{symbol}")]
    public async Task<IActionResult> GetLatestSignal(string symbol)
    {
        var signal = await _signalEngine.GetBestSignalAsync(symbol.ToUpper());
        return Ok(signal, signal != null ? "Signal found" : "No signal available");
    }

    /// <summary>Get all active (non-expired, not taken) signals for a symbol.</summary>
    [HttpGet("active/{symbol}")]
    public async Task<IActionResult> GetActiveSignals(string symbol)
    {
        var signals = await _cacheService.GetSignalsAsync(symbol.ToUpper());
        return Ok(signals);
    }

    /// <summary>Get crash/breakdown alert for a symbol.</summary>
    [HttpGet("crash/{symbol}")]
    public async Task<IActionResult> GetCrashAlert(string symbol)
    {
        var alert = await _crashDetectionEngine.GetLatestAlertAsync(symbol.ToUpper());
        return Ok(alert);
    }

    /// <summary>Generate a test signal and broadcast to dashboard (development only).</summary>
    [HttpPost("generate-dummy")]
    public async Task<IActionResult> GenerateDummySignal([FromBody] GenerateDummySignalRequest? request = null)
    {
        var symbol = request?.Symbol ?? "NIFTY";
        var signal = new SignalResult
        {
            Symbol = symbol,
            SignalType = request?.Direction == "Short" ? SignalType.BuyPut : SignalType.BuyCall,
            Setup = SetupType.Setup6_VWAPReclaim,
            SetupName = "VWAP Reclaim (Test)",
            EntryPrice = 24400 + new Random().Next(-20, 20),
            StopLoss = 24355,
            Target1 = 24470,
            Target2 = 24480,
            RiskRewardRatio = 1.5m,
            ConfidenceScore = 78,
            ProbabilityScore = 72,
            Reason = "Test signal generated via API",
            GeneratedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            IsRecommended = true,
            Rank = 1
        };

        await _eventBroadcaster.BroadcastSignalAsync(symbol, signal);
        return Ok(signal, "Test signal generated and broadcasted");
    }
}
