using Microsoft.Extensions.Logging;
using TradingCompanion.Domain.Entities;
using TradingCompanion.Domain.Enums;

namespace TradingCompanion.Core.Backtesting;

/// <summary>
/// Stage 16 — Backtest Validation Engine.
/// 
/// Prevents overfitting by splitting data into:
/// - Training period (first 60 days): optimize thresholds, calibrate setups
/// - Test period (last 30 days): validate with NO parameter changes
///
/// If test period performance degrades significantly vs training (>20% win rate drop
/// or negative expectancy), the setup is flagged as potentially overfit.
///
/// Reports per-setup metrics for both periods so you can compare.
/// </summary>
public class BacktestValidationEngine
{
    private readonly BacktestEngine _backtestEngine;
    private readonly ILogger<BacktestValidationEngine> _logger;

    // Default split: 60 days train, 30 days test
    private const int DefaultTrainDays = 60;
    private const int DefaultTestDays = 30;

    public BacktestValidationEngine(
        BacktestEngine backtestEngine,
        ILogger<BacktestValidationEngine> logger)
    {
        _backtestEngine = backtestEngine;
        _logger = logger;
    }

    /// <summary>
    /// Run held-out period validation: train on first 60 days, test on last 30 days.
    /// Returns a ValidationResult with separate metrics for each period + comparison.
    /// </summary>
    public async Task<BacktestValidationResult> ValidateAsync(
        string symbolCode,
        IReadOnlyList<Candle> allCandles,
        IReadOnlyList<Candle> dailyCandles,
        DateTime fullStartDate,
        DateTime fullEndDate,
        int trainDays = DefaultTrainDays,
        int testDays = DefaultTestDays)
    {
        var totalDays = (fullEndDate - fullStartDate).Days;
        if (totalDays < trainDays + testDays)
        {
            _logger.LogWarning(
                "Insufficient data for validation: {Days} days available, need {Required}",
                totalDays, trainDays + testDays);

            // Adjust split proportionally if not enough data
            trainDays = (int)(totalDays * 0.67); // 2/3 train
            testDays = totalDays - trainDays;     // 1/3 test
        }

        var trainEnd = fullStartDate.AddDays(trainDays);
        var testStart = trainEnd;
        var testEnd = fullEndDate;

        _logger.LogInformation(
            "Stage 16 Validation: {Symbol} | Train: {TrainStart:yyyy-MM-dd} → {TrainEnd:yyyy-MM-dd} ({TrainDays}d) | Test: {TestStart:yyyy-MM-dd} → {TestEnd:yyyy-MM-dd} ({TestDays}d)",
            symbolCode, fullStartDate, trainEnd, trainDays, testStart, testEnd, testDays);

        // === RUN TRAINING PERIOD ===
        var trainCandles = allCandles
            .Where(c => c.Timestamp.Date >= fullStartDate && c.Timestamp.Date < trainEnd)
            .ToList();

        var trainResult = await _backtestEngine.RunAsync(
            symbolCode, trainCandles, dailyCandles, fullStartDate, trainEnd);

        // === RUN TEST PERIOD ===
        var testCandles = allCandles
            .Where(c => c.Timestamp.Date >= testStart && c.Timestamp.Date <= testEnd)
            .ToList();

        var testResult = await _backtestEngine.RunAsync(
            symbolCode, testCandles, dailyCandles, testStart, testEnd);

        // === BUILD VALIDATION RESULT ===
        var validation = new BacktestValidationResult
        {
            Symbol = symbolCode,
            FullPeriodStart = fullStartDate,
            FullPeriodEnd = fullEndDate,
            TrainPeriodStart = fullStartDate,
            TrainPeriodEnd = trainEnd,
            TestPeriodStart = testStart,
            TestPeriodEnd = testEnd,
            TrainDays = trainDays,
            TestDays = testDays,
            TrainResult = trainResult,
            TestResult = testResult
        };

        // === COMPARE PERIODS & FLAG OVERFITTING ===
        validation.AnalyzeOverfitting();

        _logger.LogInformation(
            "Stage 16 Result [{Symbol}]: Train WR={TrainWR:F1}% ({TrainTrades} trades) | Test WR={TestWR:F1}% ({TestTrades} trades) | Overfit={Overfit}",
            symbolCode,
            trainResult.WinRate, trainResult.TotalTrades,
            testResult.WinRate, testResult.TotalTrades,
            validation.IsOverfit ? "YES" : "NO");

        // === PER-SETUP COMPARISON ===
        validation.SetupComparisons = BuildSetupComparisons(trainResult, testResult);

        return validation;
    }

    /// <summary>
    /// Build per-setup comparisons between train and test periods.
    /// </summary>
    private List<SetupValidationComparison> BuildSetupComparisons(
        BacktestResult trainResult,
        BacktestResult testResult)
    {
        var allSetups = trainResult.SetupBreakdown
            .Select(s => s.Setup)
            .Union(testResult.SetupBreakdown.Select(s => s.Setup))
            .Distinct();

        var comparisons = new List<SetupValidationComparison>();

        foreach (var setup in allSetups)
        {
            var trainSetup = trainResult.SetupBreakdown.FirstOrDefault(s => s.Setup == setup);
            var testSetup = testResult.SetupBreakdown.FirstOrDefault(s => s.Setup == setup);

            var comparison = new SetupValidationComparison
            {
                Setup = setup,
                SetupName = setup.ToString(),
                TrainTrades = trainSetup?.TotalTrades ?? 0,
                TrainWinRate = trainSetup?.WinRate ?? 0,
                TrainAvgProfit = trainSetup?.AvgProfit ?? 0,
                TrainTotalProfit = trainSetup?.TotalProfit ?? 0,
                TestTrades = testSetup?.TotalTrades ?? 0,
                TestWinRate = testSetup?.WinRate ?? 0,
                TestAvgProfit = testSetup?.AvgProfit ?? 0,
                TestTotalProfit = testSetup?.TotalProfit ?? 0
            };

            // Flag degradation
            if (trainSetup != null && testSetup != null)
            {
                comparison.WinRateDelta = comparison.TestWinRate - comparison.TrainWinRate;
                comparison.IsOverfit = comparison.WinRateDelta < -20 // >20% drop
                    || (comparison.TestAvgProfit < 0 && comparison.TrainAvgProfit > 0); // Went negative
            }

            comparisons.Add(comparison);
        }

        return comparisons.OrderByDescending(c => c.TestTotalProfit).ToList();
    }
}

/// <summary>
/// Result of held-out period validation (Stage 16).
/// </summary>
public class BacktestValidationResult
{
    public string Symbol { get; set; } = string.Empty;

    // Period definitions
    public DateTime FullPeriodStart { get; set; }
    public DateTime FullPeriodEnd { get; set; }
    public DateTime TrainPeriodStart { get; set; }
    public DateTime TrainPeriodEnd { get; set; }
    public DateTime TestPeriodStart { get; set; }
    public DateTime TestPeriodEnd { get; set; }
    public int TrainDays { get; set; }
    public int TestDays { get; set; }

    // Results
    public BacktestResult TrainResult { get; set; } = new();
    public BacktestResult TestResult { get; set; } = new();

    // Overfitting analysis
    public bool IsOverfit { get; set; }
    public string OverfitReason { get; set; } = string.Empty;
    public decimal WinRateDelta { get; set; }        // Test WR - Train WR (negative = degradation)
    public decimal ProfitFactorDelta { get; set; }   // Test PF - Train PF
    public decimal ExpectancyTrain { get; set; }     // Avg net profit per trade (train)
    public decimal ExpectancyTest { get; set; }      // Avg net profit per trade (test)

    // Per-setup comparison
    public List<SetupValidationComparison> SetupComparisons { get; set; } = new();

    /// <summary>
    /// Analyze if the strategy is overfit to training data.
    /// Criteria:
    /// 1. Win rate drops >20% from train → test
    /// 2. Test period has negative expectancy (avg profit per trade < 0)
    /// 3. Profit factor drops below 1.0 in test period
    /// </summary>
    public void AnalyzeOverfitting()
    {
        WinRateDelta = TestResult.WinRate - TrainResult.WinRate;
        ProfitFactorDelta = TestResult.ProfitFactor - TrainResult.ProfitFactor;

        ExpectancyTrain = TrainResult.TotalTrades > 0
            ? TrainResult.NetProfitAfterCosts / TrainResult.TotalTrades
            : 0;
        ExpectancyTest = TestResult.TotalTrades > 0
            ? TestResult.NetProfitAfterCosts / TestResult.TotalTrades
            : 0;

        var reasons = new List<string>();

        // Check 1: Win rate degradation > 20%
        if (WinRateDelta < -20)
        {
            reasons.Add($"Win rate dropped {Math.Abs(WinRateDelta):F1}% (Train: {TrainResult.WinRate:F1}% → Test: {TestResult.WinRate:F1}%)");
        }

        // Check 2: Negative expectancy in test
        if (ExpectancyTest < 0 && ExpectancyTrain > 0)
        {
            reasons.Add($"Test expectancy negative: {ExpectancyTest:F1} pts/trade (Train was +{ExpectancyTrain:F1})");
        }

        // Check 3: Profit factor < 1.0 in test (losing money)
        if (TestResult.ProfitFactor < 1.0m && TrainResult.ProfitFactor >= 1.2m)
        {
            reasons.Add($"Test profit factor {TestResult.ProfitFactor:F2} < 1.0 (Train: {TrainResult.ProfitFactor:F2})");
        }

        // Check 4: Very few trades in test (not enough data)
        if (TestResult.TotalTrades < 10)
        {
            reasons.Add($"Insufficient test trades ({TestResult.TotalTrades}) — results unreliable");
        }

        IsOverfit = reasons.Count > 0 && TestResult.TotalTrades >= 5;
        OverfitReason = reasons.Count > 0 ? string.Join(" | ", reasons) : "Strategy holds up in out-of-sample test.";
    }
}

/// <summary>
/// Per-setup comparison between training and test periods.
/// </summary>
public class SetupValidationComparison
{
    public SetupType Setup { get; set; }
    public string SetupName { get; set; } = string.Empty;

    // Training period
    public int TrainTrades { get; set; }
    public decimal TrainWinRate { get; set; }
    public decimal TrainAvgProfit { get; set; }
    public decimal TrainTotalProfit { get; set; }

    // Test period
    public int TestTrades { get; set; }
    public decimal TestWinRate { get; set; }
    public decimal TestAvgProfit { get; set; }
    public decimal TestTotalProfit { get; set; }

    // Comparison
    public decimal WinRateDelta { get; set; }  // Test - Train
    public bool IsOverfit { get; set; }
}
