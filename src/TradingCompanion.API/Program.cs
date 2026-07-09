using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Serilog;
using TradingCompanion.API.Hubs;
using TradingCompanion.API.Middleware;
using TradingCompanion.API.Services;
using TradingCompanion.Core.DependencyInjection;
using TradingCompanion.Domain.Interfaces.Services;
using TradingCompanion.Infrastructure.Data.Context;
using TradingCompanion.Infrastructure.Data.SeedData;
using TradingCompanion.Infrastructure.DependencyInjection;
using TradingCompanion.Infrastructure.External.Hangfire;
using TradingCompanion.Infrastructure.External.Hangfire.Jobs;

var builder = WebApplication.CreateBuilder(args);

// ===== LOGGING =====
builder.Host.UseSerilog((context, config) =>
{
    config.ReadFrom.Configuration(context.Configuration)
          .Enrich.FromLogContext()
          .WriteTo.Console()
          .WriteTo.File("logs/tradingcompanion-.txt", rollingInterval: RollingInterval.Day);
});

// ===== SERVICES =====
builder.Services.AddControllers();
builder.Services.AddSignalR();

builder.Services.AddSingleton<IEventBroadcaster, SignalRService>();
builder.Services.AddEndpointsApiExplorer();

// ✅ SWAGGER
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "TradingCompanion API",
        Version = "v1",
        Description = "Professional Trading Signal Generation Platform"
    });
});

// ===== CORS =====
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});



// ===== INFRASTRUCTURE SERVICES =====
builder.Services.AddInfrastructureServices(builder.Configuration);

// ===== CORE SERVICES =====
builder.Services.AddCoreServices();

// ===== HEALTH CHECKS =====
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApplicationDbContext>("Database", tags: new[] { "ready" });

// ===== HANGFIRE =====
builder.Services.AddHangfireServices(builder.Configuration);



var app = builder.Build();

// ===== PIPELINE =====
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "TradingCompanion API v1");
        c.RoutePrefix = "swagger";
    });
}

// ===== DATABASE MIGRATION & SEEDING =====
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        if (dbContext.Database.GetPendingMigrations().Any())
        {
            logger.LogInformation("Applying pending migrations...");
            await dbContext.Database.MigrateAsync();
            logger.LogInformation("Migrations applied successfully.");
        }

        logger.LogInformation("Seeding database...");
        await DatabaseSeeder.SeedAsync(dbContext);
        logger.LogInformation("Database seeding completed.");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "An error occurred while migrating/seeding the database.");
    }
}

// ===== MIDDLEWARE =====
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();

app.UseStaticFiles();
app.MapFallbackToFile("index.html");

app.UseCors("AllowAll");
app.UseRouting();
app.UseAuthorization();

// ===== HEALTH CHECKS =====
app.MapHealthChecks("/health");

// ===== HANGFIRE DASHBOARD (Simplified - no auth for development) =====
app.UseHangfireDashboard("/hangfire");

// ===== SCHEDULE JOBS =====
using (var scope = app.Services.CreateScope())
{
    var recurringJobManager = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
    var serviceProvider = scope.ServiceProvider;

    // Daily data fetch at 8:45 AM
    recurringJobManager.AddOrUpdate(
        "daily-data-fetcher",
        () => serviceProvider.GetRequiredService<DailyDataFetcherJob>().ExecuteAsync(),
        "45 8 * * *");

    // Trade monitor every minute
    recurringJobManager.AddOrUpdate(
        "trade-monitor",
        () => serviceProvider.GetRequiredService<TradeMonitorJob>().ExecuteAsync(),
        "* * * * *");

    // Regime calculator on last day of month at 3:30 PM
    recurringJobManager.AddOrUpdate(
        "regime-calculator",
        () => serviceProvider.GetRequiredService<RegimeCalculatorJob>().ExecuteAsync(),
        "30 15 L * *");

    // Candle backfill every hour
    recurringJobManager.AddOrUpdate(
        "candle-backfill",
        () => serviceProvider.GetRequiredService<CandleBackfillJob>().ExecuteAsync(),
        "0 * * * *");

    // ✅ OPTIONAL: TOTP Refresh (logs current TOTP every minute)
    recurringJobManager.AddOrUpdate(
        "totp-refresh",
        () => serviceProvider.GetRequiredService<TOTPRefreshJob>().ExecuteAsync(),
        "0 * * * * *");  // Every minute
}

// ===== ENDPOINTS =====
app.MapControllers();
app.MapHub<SignalHub>("/signalhub");

// ===== STARTUP =====
Log.Information("🚀 TradingCompanion API starting...");
Log.Information("📍 Environment: {Environment}", app.Environment.EnvironmentName);

await app.RunAsync();

public partial class Program { }
