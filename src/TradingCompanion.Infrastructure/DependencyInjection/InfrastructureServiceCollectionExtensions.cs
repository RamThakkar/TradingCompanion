using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TradingCompanion.Domain.Interfaces;
using TradingCompanion.Domain.Interfaces.Repositories;
using TradingCompanion.Domain.Interfaces.Services;
using TradingCompanion.Infrastructure.Cache;
using TradingCompanion.Infrastructure.Data.Context;
using TradingCompanion.Infrastructure.Data.Repositories;
using TradingCompanion.Infrastructure.Data.UnitOfWork;
using TradingCompanion.Infrastructure.External.AngelOne;


namespace TradingCompanion.Infrastructure.DependencyInjection;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // ===== DATABASE =====
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                sqlOptions => sqlOptions.EnableRetryOnFailure()));

        // ===== REPOSITORIES =====
        services.AddScoped(typeof(IRepository<>), typeof(GenericRepository<>));
        services.AddScoped<ICandleRepository, CandleRepository>();
        services.AddScoped<IDailyDataRepository, DailyDataRepository>();
        services.AddScoped<ISignalRepository, SignalRepository>();
        services.AddScoped<ITradeJournalRepository, TradeJournalRepository>();
        services.AddScoped<IVIXRepository, VIXRepository>();
        services.AddScoped<IRegimeRepository, RegimeRepository>();
        services.AddScoped<IPerformanceRepository, PerformanceRepository>();

        // ===== UNIT OF WORK =====
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // ===== REDIS CACHE =====
        var redisConnectionString = configuration["Redis:ConnectionString"] ?? "localhost:6379";
        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = redisConnectionString;
            options.InstanceName = "TradingCompanion";
        });

        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            return ConnectionMultiplexer.Connect(redisConnectionString);
        });

        // ===== ANGEL ONE SERVICES =====
        // ✅ Register as Singleton - BackgroundService must be Singleton
        services.AddSingleton<AngelOneAuthService>();

        // ✅ Register as Singleton (IHostedService)
        services.AddHostedService<AngelOneWebSocketService>();

        // ✅ Ensure RedisCacheService is Singleton
        services.AddSingleton<IRedisCacheService, RedisCacheService>();        

        return services;
    }
}
