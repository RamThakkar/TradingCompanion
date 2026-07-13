using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for Signal entity operations
/// </summary>
public interface ISignalRepository : IRepository<Signal>
{
    Task<IReadOnlyList<Signal>> GetSignalsForSymbolAsync(string symbolCode, DateTime startDate, DateTime endDate);

    Task<IReadOnlyList<Signal>> GetActiveSignalsAsync(string symbolCode);

    Task<Signal?> GetLatestSignalAsync(string symbolCode);

    Task<IReadOnlyList<Signal>> GetSignalsBySetupAsync(string symbolCode, SetupType setup, DateTime startDate, DateTime endDate);

    Task<IReadOnlyList<Signal>> GetSignalsWithHighProbabilityAsync(string symbolCode, decimal threshold = 70);

    Task MarkSignalAsTakenAsync(long signalId);

    Task MarkSignalAsConfirmedAsync(long signalId);

    /// <summary>Get all signals with their trade results for performance analysis.</summary>
    Task<IReadOnlyList<Signal>> GetSignalsWithResultsAsync(DateTime startDate, DateTime endDate);

    /// <summary>Update signal with exit result when trade hits SL/Target.</summary>
    Task UpdateSignalResultAsync(long symbolId, decimal entryPrice, decimal exitPrice, decimal profitPoints, string exitReason);
}