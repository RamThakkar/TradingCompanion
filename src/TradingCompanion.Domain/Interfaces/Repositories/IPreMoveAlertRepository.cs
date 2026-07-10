using TradingCompanion.Domain.Entities;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for Pre-Move Alert records — stores predictions and their outcomes.
/// </summary>
public interface IPreMoveAlertRepository : IGenericRepository<PreMoveAlertRecord>
{
    /// <summary>Get all alerts that haven't been verified yet (IsWin is null).</summary>
    Task<List<PreMoveAlertRecord>> GetPendingAlertsAsync(string symbol);

    /// <summary>Get all verified alerts for a symbol within N days (for accuracy calculation).</summary>
    Task<List<PreMoveAlertRecord>> GetVerifiedAlertsAsync(string symbol, int daysBack = 30);

    /// <summary>Get accuracy summary per signal type.</summary>
    Task<List<PreMoveAlertRecord>> GetAllAlertsAsync(string symbol, DateTime from, DateTime to);
}
