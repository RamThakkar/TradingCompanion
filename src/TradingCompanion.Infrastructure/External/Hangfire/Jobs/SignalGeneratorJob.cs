using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Models;
using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

public class SignalGeneratorJob
{
    private readonly IEventBroadcaster _eventBroadcaster;
    private readonly ILogger<SignalGeneratorJob> _logger;
    private readonly Random _random = new();

    public SignalGeneratorJob(
        IEventBroadcaster eventBroadcaster,
        ILogger<SignalGeneratorJob> logger)
    {
        _eventBroadcaster = eventBroadcaster;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        _logger.LogInformation("Generating dummy signal for testing...");

        // Generate a random signal
        var signal = new SignalResult
        {
            Symbol = "NIFTY",
            SignalType = _random.Next(2) == 0 ? SignalType.BuyCall : SignalType.BuyPut,
            Setup = SetupType.Setup6_VWAPReclaim,
            SetupName = "VWAP Reclaim",
            EntryPrice = 24400 + (_random.Next(-50, 50)),
            StopLoss = 24355 + (_random.Next(-10, 10)),
            Target1 = 24470 + (_random.Next(-10, 10)),
            Target2 = 24480 + (_random.Next(-10, 10)),
            RiskRewardRatio = 1.5m,
            ConfidenceScore = 78,
            ProbabilityScore = 72,
            Reason = "VWAP Reclaim - Gap Down Recovered (Dummy)",
            GeneratedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddMinutes(30),
            IsRecommended = true,
            Rank = 1
        };

        // Broadcast to dashboard
        await _eventBroadcaster.BroadcastSignalAsync("NIFTY", signal);
        _logger.LogInformation("Signal broadcasted: {SignalType} at {EntryPrice}",
            signal.SignalType, signal.EntryPrice);
    }
}
