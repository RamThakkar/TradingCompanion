using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces;

namespace TradingCompanion.Infrastructure.External.Hangfire.Jobs;

/// <summary>
/// Runs daily at 4:05 PM IST (after market close + DailyDataFetcher).
/// Calculates today's trading performance and stores in PerformanceDaily table.
/// 
/// This gives you a daily report card:
/// - How many trades won/lost
/// - Net P&L in points
/// - Win rate for the day
/// - Best/worst trade
/// </summary>
public class PerformanceDailyJob
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PerformanceDailyJob> _logger;

    public PerformanceDailyJob(
        IServiceScopeFactory scopeFactory,
        ILogger<PerformanceDailyJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [global::Hangfire.AutomaticRetry(Attempts = 2)]
    public async Task ExecuteAsync()
    {
        _logger.LogInformation("PerformanceDaily Job started");

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        try
        {
            var today = DateTime.UtcNow.Date;
            var symbols = await unitOfWork.SymbolRepository.GetActiveSymbolsAsync();

            foreach (var symbol in symbols)
            {
                // Check if already calculated for today
                var existing = await unitOfWork.PerformanceRepository.GetByDateAsync(symbol.Code, today);
                if (existing != null) continue;

                // Get today's closed signals
                var todaySignals = await unitOfWork.SignalRepository.GetSignalsWithResultsAsync(today, DateTime.UtcNow);
                var symbolSignals = todaySignals
                    .Where(s => s.SymbolId == symbol.Id && s.ProfitPoints != null)
                    .ToList();

                if (!symbolSignals.Any()) continue;

                var wins = symbolSignals.Count(s => s.ProfitPoints > 0);
                var losses = symbolSignals.Count(s => s.ProfitPoints < 0);
                var totalProfit = symbolSignals.Where(s => s.ProfitPoints > 0).Sum(s => s.ProfitPoints ?? 0);
                var totalLoss = Math.Abs(symbolSignals.Where(s => s.ProfitPoints < 0).Sum(s => s.ProfitPoints ?? 0));
                var netPnL = totalProfit - totalLoss;
                var winRate = (wins + losses) > 0 ? (decimal)wins / (wins + losses) * 100 : 0;
                var avgRR = symbolSignals.Average(s => s.RiskRewardRatio);

                var perf = new PerformanceDaily
                {
                    SymbolId = symbol.Id,
                    TradeDate = today,
                    TotalTrades = wins + losses,
                    WinningTrades = wins,
                    LosingTrades = losses,
                    TotalProfitPoints = totalProfit,
                    TotalLossPoints = totalLoss,
                    NetProfitPoints = netPnL,
                    WinRate = Math.Round(winRate, 1),
                    AvgRiskReward = Math.Round(avgRR, 2),
                    CreatedAt = DateTime.UtcNow
                };

                await unitOfWork.PerformanceRepository.AddAsync(perf);
                await unitOfWork.SaveChangesAsync();

                _logger.LogInformation(
                    "PerformanceDaily: {Symbol} | Trades: {Total} | W: {Wins} L: {Losses} | Net: {PnL:F1}pts | WR: {WR:F0}%",
                    symbol.Code, wins + losses, wins, losses, netPnL, winRate);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PerformanceDaily Job failed");
            throw;
        }
    }
}
