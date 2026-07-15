using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradingCompanion.Core.Backtesting;
using TradingCompanion.Core.Engine;
using TradingCompanion.Core.Engine.MarketStructure;
using TradingCompanion.Core.Setups;
using TradingCompanion.Core.Setups.MorningScalps;
using TradingCompanion.Core.Setups.MorningTrend;
using TradingCompanion.Core.Setups.SecondHalf;
using TradingCompanion.Core.Setups.ExpiryDay;
using TradingCompanion.Core.Setups.PremiumAlpha;
using TradingCompanion.Domain.Interfaces.Services;

namespace TradingCompanion.Core.DependencyInjection;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        // Register Technical Indicator Service
        services.AddScoped<ITechnicalIndicatorService, TechnicalIndicatorService>();

        // Register Probability Engine
        services.AddScoped<IProbabilityEngine, ProbabilityEngine>();

        // Register Crash Detection Engine
        services.AddScoped<ICrashDetectionEngine, CrashDetectionEngine>();

        // Register Regime Calculator
        services.AddScoped<IRegimeCalculator, RegimeCalculator>();

        // Register Three-Tier Confirmation Engine
        services.AddScoped<ThreeTierConfirmationEngine>();

        // Register Signal Engine
        services.AddScoped<ISignalEngine, SignalEngine>();

        // Register Backtest Engine
        services.AddScoped<Backtesting.BacktestEngine>();

        // Register Market Structure services
        services.AddScoped<SupportResistanceEngine>();
        services.AddScoped<MultiTimeframeAnalyzer>();
        services.AddScoped<SignalQualityGrader>();

        // Register Pre-Move Alert Engine
        services.AddScoped<PreMoveAlertEngine>();
        services.AddScoped<PreMoveAlertTracker>();

        // Register Performance Service
        services.AddScoped<IPerformanceService, PerformanceService>();

        // ===== REGISTER ALL SETUPS =====
        // Morning Scalps
        services.AddScoped<SetupBase, Setup1_OpeningRangeBreakout>();
        services.AddScoped<SetupBase, Setup2_GapFillScalp>();
        services.AddScoped<SetupBase, Setup3_930RejectionWick>();

        // Morning Trend
        services.AddScoped<SetupBase, Setup4_10AMBreakout>();
        services.AddScoped<SetupBase, Setup5_20EMAPullback>();
        services.AddScoped<SetupBase, Setup6_VWAPReclaim>();
        services.AddScoped<SetupBase, Setup7_TrendDayBreakout>();

        // Second Half
        services.AddScoped<SetupBase, Setup8_LunchBreakRange>();
        services.AddScoped<SetupBase, Setup9_2PMReversal>();
        services.AddScoped<SetupBase, Setup10_ClosingMomentum>();

        // Expiry Day
        services.AddScoped<SetupBase, Setup11_ExpiryBreakout>();
        services.AddScoped<SetupBase, Setup12_ExpiryPin>();

        // Premium Alpha
        services.AddScoped<SetupBase, Setup13_OversoldGapRecovery>();
        // Setup14_WeeklyPivotTrap: DISABLED (0% win rate across all symbols in backtest)
        // services.AddScoped<SetupBase, Setup14_WeeklyPivotTrap>();
        services.AddScoped<SetupBase, Setup15_MonthlyExpiryPin>();
        services.AddScoped<SetupBase, Setup16_ADXBreakout>();
        services.AddScoped<SetupBase, Setup17_ATRSpikeScalp>();
        services.AddScoped<SetupBase, Setup18_RSIDivergence>();
        services.AddScoped<SetupBase, Setup19_MomentumFlow>();
        services.AddScoped<SetupBase, Setup20_PDHLiquidityGrab>();
        services.AddScoped<SetupBase, Setup21_PDLLiquidityGrab>();
        // Setup23_InsideBarExplosion: DISABLED (23-25% win rate — had stray return null bug, consistently loses)
        // services.AddScoped<SetupBase, Setup23_InsideBarExplosion>();
        services.AddScoped<SetupBase, Setup24_EngulfingBreakout>();
        services.AddScoped<SetupBase, Setup27_QuarterlyRebalancing>();

        // Analysis Engine
        services.AddScoped<AnalysisEngine>();

        // Simple Signal Engine (Ram's style — 3 setups, 2-3 conditions each)
        // Scoped (depends on scoped ITechnicalIndicatorService) but uses singleton tracker
        services.AddSingleton<SignalTrackerService>();
        services.AddScoped<SimpleSignalEngine>();

        // Day Classification Engine (Stage 0 — gates all setups)
        services.AddScoped<DayClassificationEngine>();

        // Compression Detection Engine (Stage 5A — powers Setup 5 + PreMoveAlert)
        services.AddScoped<CompressionDetectionEngine>();

        // Spec-based Signal Engine (replaces SimpleSignalEngine)
        // Scoped (depends on scoped services) but state persists via SignalTrackerService (singleton)
        services.AddScoped<SpecSignalEngine>();

        // Trailing Stop Manager
        services.AddScoped<Engine.TrailingStopManager>();

        // Position Sizing & P&L Tracking
        services.AddSingleton<IPositionSizingService, PositionSizingService>();
        services.AddSingleton<IDailyPnLTracker, DailyPnLTracker>();

        return services;
    }
}