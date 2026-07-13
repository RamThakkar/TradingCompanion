using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for TradeJournal entity operations
/// </summary>
public interface ITradeJournalRepository : IRepository<TradeJournal>
{
    Task<IReadOnlyList<TradeJournal>> GetTradesForSymbolAsync(string symbolCode, DateTime startDate, DateTime endDate);

    Task<IReadOnlyList<TradeJournal>> GetOpenTradesAsync(string symbolCode);

    Task<TradeJournal?> GetActiveTradeAsync(string symbolCode);

    Task<TradeJournal?> GetAnyOpenTradeAsync();

    Task<IReadOnlyList<TradeJournal>> GetTradesByStatusAsync(string symbolCode, TradeStatus status);

    Task<IReadOnlyList<TradeJournal>> GetDailyTradesAsync(string symbolCode, DateTime date);

    Task UpdateTradeStatusAsync(long tradeId, TradeStatus status, decimal? exitPrice = null);
}