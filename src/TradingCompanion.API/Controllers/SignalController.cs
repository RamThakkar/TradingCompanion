using Microsoft.AspNetCore.Mvc;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Models;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.API.Controllers;

/// <summary>
/// Controller for trading signals
/// </summary>
[Route("api/[controller]")]
public class SignalController : BaseApiController
{
    private readonly ISignalEngine _signalEngine;
    private readonly ICrashDetectionEngine _crashDetectionEngine;
    private readonly IRedisCacheService _cacheService;
    private readonly ILogger<SignalController> _logger;

    public SignalController(
        ISignalEngine signalEngine,
        ICrashDetectionEngine crashDetectionEngine,
        IRedisCacheService cacheService,
        ILogger<SignalController> logger)
    {
        _signalEngine = signalEngine;
        _crashDetectionEngine = crashDetectionEngine;
        _cacheService = cacheService;
        _logger = logger;
    }

    /// <summary>
    /// Get the latest signal for a symbol
    /// </summary>
    [HttpGet("latest/{symbol}")]
    public async Task<IActionResult> GetLatestSignal(string symbol)
    {
        try
        {
            var signal = await _signalEngine.GetBestSignalAsync(symbol.ToUpper());
            return OkResult(signal, signal != null ? "Signal found" : "No signal available");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting latest signal for {Symbol}", symbol);
            return ErrorResult($"Error retrieving signal: {ex.Message}");
        }
    }

    /// <summary>
    /// Get all active signals for a symbol
    /// </summary>
    [HttpGet("active/{symbol}")]
    public async Task<IActionResult> GetActiveSignals(string symbol)
    {
        try
        {
            var signals = await _cacheService.GetSignalsAsync(symbol.ToUpper());
            return OkResult(signals);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting active signals for {Symbol}", symbol);
            return ErrorResult($"Error retrieving signals: {ex.Message}");
        }
    }

    /// <summary>
    /// Force generate signals for a symbol
    /// </summary>
    [HttpPost("generate/{symbol}")]
    public async Task<IActionResult> GenerateSignals(
        string symbol,
        [FromBody] GenerateSignalRequest request)
    {
        try
        {
            // This would call the signal engine with the provided data
            // For now, return a placeholder
            return OkResult(new { Message = "Signal generation started" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating signals for {Symbol}", symbol);
            return ErrorResult($"Error generating signals: {ex.Message}");
        }
    }

    /// <summary>
    /// Get crash alert for a symbol
    /// </summary>
    [HttpGet("crash/{symbol}")]
    public async Task<IActionResult> GetCrashAlert(string symbol)
    {
        try
        {
            var alert = await _crashDetectionEngine.GetLatestAlertAsync(symbol.ToUpper());
            return OkResult(alert);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting crash alert for {Symbol}", symbol);
            return ErrorResult($"Error retrieving crash alert: {ex.Message}");
        }
    }

    /// <summary>
    /// Acknowledge a signal (mark as taken)
    /// </summary>
    [HttpPost("acknowledge/{signalId}")]
    public async Task<IActionResult> AcknowledgeSignal(long signalId)
    {
        try
        {
            // This would mark the signal as taken in the database
            // For now, return a placeholder
            return OkResult(new { SignalId = signalId, Acknowledged = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error acknowledging signal {SignalId}", signalId);
            return ErrorResult($"Error acknowledging signal: {ex.Message}");
        }
    }

    /// <summary>
    /// Manually generate a dummy signal for testing
    /// </summary>
    [HttpPost("generate-dummy")]
    public async Task<IActionResult> GenerateDummySignal([FromBody] GenerateDummySignalRequest? request = null)
    {
        try
        {
            var symbol = request?.Symbol ?? "NIFTY";
            var signal = new SignalResult
            {
                Symbol = symbol,
                SignalType = request?.Direction == "Short" ? SignalType.BuyPut : SignalType.BuyCall,
                Setup = SetupType.Setup6_VWAPReclaim,
                SetupName = "VWAP Reclaim (Manual)",
                EntryPrice = 24400 + (new Random().Next(-20, 20)),
                StopLoss = 24355,
                Target1 = 24470,
                Target2 = 24480,
                RiskRewardRatio = 1.5m,
                ConfidenceScore = 78,
                ProbabilityScore = 72,
                Reason = "Manual test signal generated via API",
                GeneratedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(30),
                IsRecommended = true,
                Rank = 1
            };

            // Broadcast to dashboard
            var hub = HttpContext.RequestServices.GetRequiredService<IEventBroadcaster>();
            await hub.BroadcastSignalAsync(symbol, signal);

            return OkResult(signal, "Dummy signal generated and broadcasted");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating dummy signal");
            return ErrorResult($"Error generating signal: {ex.Message}");
        }
    }

    public class GenerateDummySignalRequest
    {
        public string Symbol { get; set; } = "NIFTY";
        public string Direction { get; set; } = "Long";
    }
}

/// <summary> 
/// Request model for generating signals
/// </summary>
public class GenerateSignalRequest
{
    public string Symbol { get; set; } = string.Empty;
    public int CandleCount { get; set; } = 50;
}
