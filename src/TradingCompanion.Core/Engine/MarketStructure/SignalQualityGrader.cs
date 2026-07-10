using TradingCompanion.Domain.Enums;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.Engine.MarketStructure;

/// <summary>
/// Grades every signal A+/A/B/C/D based on multiple factors.
/// Also applies smart filters (lunch zone, expiry, max trades).
/// 
/// The grader is the FINAL gate before a signal is broadcast.
/// Only Grade B or above gets sent to the dashboard.
/// </summary>
public class SignalQualityGrader
{
    /// <summary>
    /// Grade a signal and decide whether it should be broadcast.
    /// </summary>
    public SignalGradeResult Grade(
        SignalEvaluation signal,
        MTFAnalysis mtfAnalysis,
        SRLevel? nearestSR,
        MarketContext context,
        int tradesToday,
        bool isExpiryDay)
    {
        var result = new SignalGradeResult
        {
            Signal = signal,
            BaseConfidence = signal.ConfidenceScore
        };

        decimal totalScore = signal.ConfidenceScore;
        var reasons = new List<string>();

        // ===== 1. MTF ALIGNMENT =====
        var mtfAdjustment = mtfAnalysis.GetConfidenceAdjustment(signal.SignalType);
        totalScore += mtfAdjustment;

        if (mtfAnalysis.IsFullyAligned(signal.SignalType))
            reasons.Add("3TF aligned");
        else if (mtfAnalysis.IsConflicting(signal.SignalType))
            reasons.Add("Counter-trend (MTF conflict -15%)");

        // ===== 2. S/R CONFLUENCE =====
        if (nearestSR != null)
        {
            var srBoost = nearestSR.TouchCount >= 4 ? 10m
                : nearestSR.TouchCount >= 3 ? 7m
                : nearestSR.TouchCount >= 2 ? 4m : 0m;

            // Only boost if S/R supports the direction
            var srSupportsSignal =
                (signal.SignalType == SignalType.BuyCall && nearestSR.Type != SRType.Resistance) ||
                (signal.SignalType == SignalType.BuyPut && nearestSR.Type != SRType.Support);

            if (srSupportsSignal)
            {
                totalScore += srBoost;
                reasons.Add($"Near {nearestSR.TouchCount}-touch {nearestSR.Type} at {nearestSR.Price:F0}");
            }
            else
            {
                // Signal direction is INTO resistance/support = dangerous
                totalScore -= 8m;
                reasons.Add($"WARNING: Target blocked by {nearestSR.Type} at {nearestSR.Price:F0}");
            }
        }

        // ===== 3. FIBONACCI CONFLUENCE =====
        if (signal.HasFibConfluence)
        {
            reasons.Add($"Fib {signal.FibLevel}");
            // Fib boost already applied in CreateSignal, don't double-count
        }

        // ===== 4. LUNCH ZONE FILTER (11:00 - 13:00) =====
        var isLunchZone = context.CurrentTime >= new TimeSpan(11, 0, 0) &&
                          context.CurrentTime <= new TimeSpan(13, 0, 0);

        if (isLunchZone)
        {
            // Allowed ONLY if R:R > 2.0 AND ADX > 25
            if (signal.RiskReward < 2.0m || context.ADX < 25)
            {
                result.IsFiltered = true;
                result.FilterReason = "Lunch zone: R:R < 2.0 or ADX < 25";
                result.Grade = SignalGrade.D;
                return result;
            }
            totalScore -= 5m; // Small penalty for lunch zone
            reasons.Add("Lunch zone (caution)");
        }

        // ===== 5. EXPIRY DAY FILTER =====
        if (isExpiryDay)
        {
            var afterLunchOnExpiry = context.CurrentTime >= new TimeSpan(13, 30, 0);

            if (afterLunchOnExpiry)
            {
                // After 1:30 PM on expiry: only allow if VERY strong
                if (totalScore < 75 || signal.RiskReward < 2.5m || context.ADX < 30)
                {
                    result.IsFiltered = true;
                    result.FilterReason = "Expiry after 1:30 PM: signal not strong enough";
                    result.Grade = SignalGrade.D;
                    return result;
                }
                reasons.Add("Late expiry (high conviction only)");
            }
        }

        // ===== 6. MAX TRADES/DAY =====
        if (tradesToday >= 4)
        {
            result.IsFiltered = true;
            result.FilterReason = "Daily limit reached (4/4 trades taken)";
            result.Grade = SignalGrade.D;
            return result;
        }

        // ===== 7. VOLUME CONFIRMATION (if available) =====
        // Volume data comes from candle — checked in setup already

        // ===== CALCULATE FINAL GRADE =====
        totalScore = Math.Max(0, Math.Min(100, totalScore));
        result.FinalConfidence = totalScore;
        result.Reasons = reasons;

        result.Grade = totalScore >= 80 ? SignalGrade.APlus
            : totalScore >= 70 ? SignalGrade.A
            : totalScore >= 60 ? SignalGrade.B
            : totalScore >= 50 ? SignalGrade.C
            : SignalGrade.D;

        // Only broadcast Grade B or above (documented threshold — balances quality vs trade count)
        result.ShouldBroadcast = result.Grade <= SignalGrade.B;

        return result;
    }
}

/// <summary>
/// Result of signal quality grading.
/// </summary>
public class SignalGradeResult
{
    public SignalEvaluation Signal { get; set; } = null!;
    public SignalGrade Grade { get; set; }
    public decimal BaseConfidence { get; set; }
    public decimal FinalConfidence { get; set; }
    public List<string> Reasons { get; set; } = new();
    public bool ShouldBroadcast { get; set; }
    public bool IsFiltered { get; set; }
    public string? FilterReason { get; set; }

    /// <summary>Human-readable grade with reasoning.</summary>
    public string Summary =>
        IsFiltered ? $"FILTERED: {FilterReason}"
        : $"Grade {Grade} ({FinalConfidence:F0}%) — {string.Join(" | ", Reasons)}";
}

/// <summary>Signal quality grade.</summary>
public enum SignalGrade
{
    APlus = 0,  // 80-100% — Take full size, all TFs aligned
    A = 1,      // 70-80% — Take trade, strong signal
    B = 2,      // 60-70% — Take reduced size, one concern
    C = 3,      // 50-60% — Only if R:R > 2.5:1
    D = 4       // < 50% — Skip
}
