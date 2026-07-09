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

        // ===== REPOSITORIES (accessed via IUnitOfWork only) =====
        services.AddScoped(typeof(IRepository<>), typeof(GenericRepository<>));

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
        services.AddSingleton<AngelOneAuthService>();
        services.AddSingleton<AngelOneHistoricalService>();
        services.AddHostedService<AngelOneWebSocketService>();

        // RedisCacheService as Singleton (shared across scopes)
        services.AddSingleton<IRedisCacheService, RedisCacheService>();        

        return services;
    }
}
