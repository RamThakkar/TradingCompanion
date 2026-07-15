using Hangfire;
using Hangfire.SqlServer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TradingCompanion.Infrastructure.External.Hangfire.Jobs;

namespace TradingCompanion.Infrastructure.External.Hangfire;

public static class HangfireConfig
{
    public static IServiceCollection AddHangfireServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        services.AddHangfire(config =>
        {
            config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                  .UseSimpleAssemblyNameTypeSerializer()
                  .UseRecommendedSerializerSettings()
                  .UseSqlServerStorage(connectionString, new SqlServerStorageOptions
                  {
                      CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
                      SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
                      QueuePollInterval = TimeSpan.Zero,
                      UseRecommendedIsolationLevel = true,
                      DisableGlobalLocks = true
                  });
        });

        services.AddHangfireServer(options =>
        {
            options.WorkerCount = 5;
            options.Queues = new[] { "default", "critical", "data-fetch", "trade-monitor" };
        });

        // ===== REGISTER JOBS =====
        services.AddScoped<DailyDataFetcherJob>();
        services.AddScoped<TradeMonitorJob>();
        services.AddScoped<RegimeCalculatorJob>();
        services.AddScoped<CandleBackfillJob>();
        services.AddScoped<TOTPRefreshJob>();
        services.AddScoped<SignalGeneratorJob>();
        services.AddScoped<VIXLiveRefreshJob>();
        services.AddScoped<PerformanceDailyJob>();

        return services;
    }
}
