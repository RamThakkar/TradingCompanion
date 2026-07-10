using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine;

/// <summary>
/// Tracks Pre-Move Alert predictions and verifies them against actual market movement.
/// 
/// Flow:
/// 1. PreMoveAlertEngine fires alert → RecordAlert() saves to DB
/// 2. After 4 candles (60 min), VerifyPendingAlerts() checks if move happened
/// 3. If price moved > 1×ATR in predicted direction → WIN
/// 4. If price didn't move or moved opposite → LOSS
/// 
/// Over time, this builds an accuracy database that can be used to:
/// - Tune alert score thresholds
/// - Weight individual signals differently
/// - Show accuracy % on dashboard ("This alert type is 78% accurate")
/// </summary>
public class PreMoveAlertTracker
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITechnicalIndicatorService _indicatorService;
    private readonly ILogger<PreMoveAlertTracker> _logger;

    // How many candles to wait before verifying (4 candles × 15 min = 60 min)
    private const int VerificationCandleCount = 4;
    // Move must be > this × ATR to count as "win" (move happened)
    private const decimal MinMoveForWin = 1.0m;

    public PreMoveAlertTracker(
        IUnitOfWork unitOfWork,
        ITechnicalIndicatorService indicatorService,
        ILogger<PreMoveAlertTracker> logger)
    {
        _unitOfWork = unitOfWork;
        _indicatorService = indicatorService;
        _logger = logger;
    }

    /// <summary>
    /// Record a new pre-move alert to the database.
    /// Called immediately when PreMoveAlertEngine fires a Warm/Hot/Imminent alert.
    /// </summary>
    public async Task RecordAlertAsync(PreMoveAlert alert, decimal currentPrice, decimal atr)
    {
        if (!alert.ShouldAlert) return;

        try
        {
            var record = new PreMoveAlertRecord
            {
                Symbol = alert.Symbol,
                AlertTime = DateTime.UtcNow,
                Score = alert.Score,
                Level = alert.Level.ToString(),
                SignalsDetected = string.Join(" | ", alert.Signals),
                PredictedDirection = (alert.DirectionHint ?? "").Contains("BULLISH") ? "Bullish" : "Bearish",
                PriceAtAlert = currentPrice,
                ATRAtAlert = atr,
                IsWin = null, // Not yet verified
                HadATRCompression = alert.Signals.Any(s => s.Contains("ATR compression") || s.Contains("compression")),
                HadADXRising = alert.Signals.Any(s => s.Contains("ADX")),
                HadInsideBar = alert.Signals.Any(s => s.Contains("Inside bar") || s.Contains("Tight range")),
                HadVolumeDryUp = alert.Signals.Any(s => s.Contains("Volume")),
                HadEMAConvergence = alert.Signals.Any(s => s.Contains("EMA") || s.Contains("converging"))
            };

            await _unitOfWork.PreMoveAlertRepository.AddAsync(record);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation(
                "Pre-move alert recorded: {Symbol} Score={Score} Level={Level} Direction={Dir} Price={Price}",
                alert.Symbol, alert.Score, alert.Level, record.PredictedDirection, currentPrice);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record pre-move alert for {Symbol}", alert.Symbol);
        }
    }

    /// <summary>
    /// Verify pending alerts that are old enough (4+ candles passed).
    /// Call this every candle close after signal generation.
    /// 
    /// Checks: did the predicted move actually happen?
    /// Win = price moved > 1×ATR in the predicted direction
    /// Loss = no meaningful move or moved in opposite direction
    /// </summary>
    public async Task VerifyPendingAlertsAsync(string symbolCode, decimal currentPrice)
    {
        try
        {
            var pendingAlerts = await _unitOfWork.PreMoveAlertRepository
                .GetPendingAlertsAsync(symbolCode);

            foreach (var record in pendingAlerts)
            {
                // Check if enough time has passed (60 min = 4 × 15-min candles)
                var minutesPassed = (DateTime.UtcNow - record.AlertTime).TotalMinutes;
                if (minutesPassed < 60) continue; // Too early to verify

                // Calculate actual move
                var actualMove = currentPrice - record.PriceAtAlert;
                var isBullishPrediction = record.PredictedDirection == "Bullish";

                // Directional move: positive if moved in predicted direction
                var directionalMove = isBullishPrediction ? actualMove : -actualMove;

                // Was the move significant? (> 1× ATR in predicted direction)
                var isWin = directionalMove > record.ATRAtAlert * MinMoveForWin;

                // Update the record
                record.IsWin = isWin;
                record.PriceAfter = currentPrice;
                record.ActualMovePoints = directionalMove;
                record.VerifiedAt = DateTime.UtcNow;
                record.CandlesUntilMove = (int)(minutesPassed / 15);

                if (isWin)
                {
                    record.VerificationNotes = $"WIN: Moved {directionalMove:F0}pts in predicted direction ({directionalMove / record.ATRAtAlert:F1}× ATR)";
                }
                else if (directionalMove > 0)
                {
                    record.VerificationNotes = $"LOSS (weak): Moved {directionalMove:F0}pts (only {directionalMove / record.ATRAtAlert:F1}× ATR, needed {MinMoveForWin}×)";
                }
                else
                {
                    record.VerificationNotes = $"LOSS (wrong): Moved {Math.Abs(directionalMove):F0}pts in OPPOSITE direction";
                }

                _unitOfWork.PreMoveAlertRepository.Update(record);

                _logger.LogInformation(
                    "Pre-move alert verified: {Symbol} | {Result} | Score={Score} | Predicted={Dir} | Actual={Move:F0}pts",
                    symbolCode, isWin ? "WIN ✅" : "LOSS ❌", record.Score, record.PredictedDirection, directionalMove);
            }

            if (pendingAlerts.Any())
            {
                await _unitOfWork.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to verify pending alerts for {Symbol}", symbolCode);
        }
    }

    /// <summary>
    /// Get accuracy statistics for a symbol.
    /// Returns: overall accuracy, per-signal accuracy, best score threshold.
    /// </summary>
    public async Task<PreMoveAccuracyStats> GetAccuracyStatsAsync(string symbolCode, int daysBack = 30)
    {
        var stats = new PreMoveAccuracyStats { Symbol = symbolCode };

        try
        {
            var records = await _unitOfWork.PreMoveAlertRepository
                .GetVerifiedAlertsAsync(symbolCode, daysBack);

            if (!records.Any()) return stats;

            stats.TotalAlerts = records.Count;
            stats.Wins = records.Count(r => r.IsWin == true);
            stats.Losses = records.Count(r => r.IsWin == false);
            stats.OverallAccuracy = stats.TotalAlerts > 0
                ? (decimal)stats.Wins / stats.TotalAlerts * 100 : 0;

            // Per-signal accuracy
            stats.ATRCompressionAccuracy = CalcAccuracy(records.Where(r => r.HadATRCompression));
            stats.ADXRisingAccuracy = CalcAccuracy(records.Where(r => r.HadADXRising));
            stats.InsideBarAccuracy = CalcAccuracy(records.Where(r => r.HadInsideBar));
            stats.VolumeDryUpAccuracy = CalcAccuracy(records.Where(r => r.HadVolumeDryUp));
            stats.EMAConvergenceAccuracy = CalcAccuracy(records.Where(r => r.HadEMAConvergence));

            // Best score threshold (what minimum score gives best accuracy?)
            stats.AccuracyAtScore50 = CalcAccuracy(records.Where(r => r.Score >= 50));
            stats.AccuracyAtScore60 = CalcAccuracy(records.Where(r => r.Score >= 60));
            stats.AccuracyAtScore70 = CalcAccuracy(records.Where(r => r.Score >= 70));
            stats.AccuracyAtScore80 = CalcAccuracy(records.Where(r => r.Score >= 80));

            // Average move when win
            var wins = records.Where(r => r.IsWin == true && r.ActualMovePoints.HasValue).ToList();
            stats.AvgWinMovePoints = wins.Any() ? wins.Average(r => r.ActualMovePoints!.Value) : 0;

            // Best time of day
            var timeGroups = records.Where(r => r.IsWin == true)
                .GroupBy(r => r.AlertTime.Hour)
                .OrderByDescending(g => g.Count());
            stats.BestHour = timeGroups.FirstOrDefault()?.Key ?? 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get accuracy stats for {Symbol}", symbolCode);
        }

        return stats;
    }

    private decimal CalcAccuracy(IEnumerable<PreMoveAlertRecord> records)
    {
        var list = records.Where(r => r.IsWin.HasValue).ToList();
        if (!list.Any()) return 0;
        return (decimal)list.Count(r => r.IsWin == true) / list.Count * 100;
    }
}

/// <summary>Accuracy statistics for pre-move alerts.</summary>
public class PreMoveAccuracyStats
{
    public string Symbol { get; set; } = string.Empty;
    public int TotalAlerts { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public decimal OverallAccuracy { get; set; }

    // Per-signal accuracy
    public decimal ATRCompressionAccuracy { get; set; }
    public decimal ADXRisingAccuracy { get; set; }
    public decimal InsideBarAccuracy { get; set; }
    public decimal VolumeDryUpAccuracy { get; set; }
    public decimal EMAConvergenceAccuracy { get; set; }

    // Score threshold accuracy
    public decimal AccuracyAtScore50 { get; set; }
    public decimal AccuracyAtScore60 { get; set; }
    public decimal AccuracyAtScore70 { get; set; }
    public decimal AccuracyAtScore80 { get; set; }

    // Additional insights
    public decimal AvgWinMovePoints { get; set; }
    public int BestHour { get; set; }

    public string Summary =>
        $"Accuracy: {OverallAccuracy:F0}% ({Wins}W/{Losses}L from {TotalAlerts} alerts) | " +
        $"Best signals: ATR={ATRCompressionAccuracy:F0}%, ADX={ADXRisingAccuracy:F0}%, InsideBar={InsideBarAccuracy:F0}%";
}
