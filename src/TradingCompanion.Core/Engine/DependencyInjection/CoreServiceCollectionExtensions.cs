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
        // DEPRECATED: services.AddScoped<ThreeTierConfirmationEngine>();

        // OLD SignalEngine + 22 Setups: REMOVED (replaced by SpecSignalEngine)
        // Kept BacktestEngine registration (uses SetupBase for legacy backtest/simple endpoint)
        services.AddScoped<ISignalEngine, SignalEngine>(); // Keep for DI resolution (controllers reference it)

        // Register Backtest Engine
        services.AddScoped<Backtesting.BacktestEngine>();

        // Register Market Structure services
        services.AddScoped<SupportResistanceEngine>();
        services.AddScoped<MultiTimeframeAnalyzer>();
        services.AddScoped<SignalQualityGrader>();

        // Register Pre-Move Alert Engine (kept for /api/backtest/premove endpoint)
        services.AddScoped<PreMoveAlertEngine>();
        services.AddScoped<PreMoveAlertTracker>();

        // Register Performance Service
        services.AddScoped<IPerformanceService, PerformanceService>();

        // ===== OLD SETUPS: Registration kept ONLY for BacktestEngine dependency =====
        // These NEVER fire in live trading (old SignalEngine is removed from WebSocket flow)
        services.AddScoped<SetupBase, Setup1_OpeningRangeBreakout>();
        services.AddScoped<SetupBase, Setup2_GapFillScalp>();
        services.AddScoped<SetupBase, Setup3_930RejectionWick>();
        services.AddScoped<SetupBase, Setup4_10AMBreakout>();
        services.AddScoped<SetupBase, Setup5_20EMAPullback>();
        services.AddScoped<SetupBase, Setup6_VWAPReclaim>();
        services.AddScoped<SetupBase, Setup7_TrendDayBreakout>();
        services.AddScoped<SetupBase, Setup8_LunchBreakRange>();
        services.AddScoped<SetupBase, Setup9_2PMReversal>();
        services.AddScoped<SetupBase, Setup10_ClosingMomentum>();
        services.AddScoped<SetupBase, Setup11_ExpiryBreakout>();
        services.AddScoped<SetupBase, Setup12_ExpiryPin>();
        services.AddScoped<SetupBase, Setup13_OversoldGapRecovery>();
        services.AddScoped<SetupBase, Setup15_MonthlyExpiryPin>();
        services.AddScoped<SetupBase, Setup16_ADXBreakout>();
        services.AddScoped<SetupBase, Setup17_ATRSpikeScalp>();
        services.AddScoped<SetupBase, Setup18_RSIDivergence>();
        services.AddScoped<SetupBase, Setup19_MomentumFlow>();
        services.AddScoped<SetupBase, Setup20_PDHLiquidityGrab>();
        services.AddScoped<SetupBase, Setup21_PDLLiquidityGrab>();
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

        // Breakout Retest Engine (Setup 6 — watches for pullback to broken levels)
        // Singleton: maintains active breakout levels across candle close scopes
        services.AddSingleton<BreakoutRetestEngine>();

        // Momentum Burst Engine (Setup 8 — 1-min candle scalp)
        // Singleton: maintains its own per-day dedup tracker
        services.AddSingleton<MomentumBurstEngine>();

        // Trailing Stop Manager
        services.AddScoped<Engine.TrailingStopManager>();

        // Position Sizing & P&L Tracking
        services.AddSingleton<IPositionSizingService, PositionSizingService>();
        services.AddSingleton<IDailyPnLTracker, DailyPnLTracker>();

        return services;
    }
}