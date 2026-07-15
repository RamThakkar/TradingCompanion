using Hangfire;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.EntityFrameworkCore;
using Serilog;
using TradingCompanion.API.Hubs;
using TradingCompanion.API.Middleware;
using TradingCompanion.API.Services;
using TradingCompanion.Application.DependencyInjection;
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
builder.Services.AddEndpointsApiExplorer();

// FluentValidation - auto-register all validators in the API assembly
builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddFluentValidationAutoValidation();

// Override default model state validation to use our ApiResponse format
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState
            .Where(ms => ms.Value?.Errors.Count > 0)
            .ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value!.Errors.Select(e => e.ErrorMessage).ToArray());

        var response = TradingCompanion.BuildingBlocks.Responses.ApiResponseFactory.ValidationError(errors);
        return new Microsoft.AspNetCore.Mvc.ObjectResult(response) { StatusCode = 422 };
    };
});

// SignalR
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
});

// Event Broadcaster (SignalR-based) - registered ONCE as singleton
builder.Services.AddSingleton<IEventBroadcaster, SignalRService>();

// Swagger
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new()
    {
        Title = "TradingCompanion API",
        Version = "v1",
        Description = "Professional Trading Signal Generation Platform"
    });
});

// ===== CORS (SignalR-compatible) =====
builder.Services.AddCors(options =>
{
    options.AddPolicy("SignalRPolicy", policy =>
    {
        policy.SetIsOriginAllowed(_ => true) // Allow any origin
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials(); // Required for SignalR
    });
});

// ===== INFRASTRUCTURE SERVICES (DB, Redis, AngelOne, Repositories) =====
builder.Services.AddInfrastructureServices(builder.Configuration);

// ExpiryService — fetches real expiry dates from Angel One instrument master (singleton, cached)
builder.Services.AddSingleton<TradingCompanion.Infrastructure.External.AngelOne.ExpiryService>();

// ===== APPLICATION SERVICES (AutoMapper) =====
builder.Services.AddApplicationServices();

// ===== CORE SERVICES (SignalEngine, Setups, Indicators, etc.) =====
builder.Services.AddCoreServices();

// ===== HANGFIRE =====
builder.Services.AddHangfireServices(builder.Configuration);

// ===== HEALTH CHECKS =====
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApplicationDbContext>("Database", tags: new[] { "ready" });

var app = builder.Build();

// ===== MIDDLEWARE PIPELINE (ORDER MATTERS!) =====

// 1. Exception handling (must be first to catch everything)
app.UseMiddleware<ExceptionHandlingMiddleware>();

// 2. Request logging
app.UseMiddleware<RequestLoggingMiddleware>();

// 3. Swagger (enabled for testing phase — disable in production later)
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "TradingCompanion API v1");
    c.RoutePrefix = "swagger";
});

// 4. Static files (for index.html dashboard)
app.UseStaticFiles();

// 5. CORS
app.UseCors("SignalRPolicy");

// 6. Routing
app.UseRouting();

// 7. Auth (if needed later)
app.UseAuthorization();

// 8. Health checks
app.MapHealthChecks("/health");

// 9. Hangfire dashboard (open for testing phase — add auth before commercial use)
app.UseHangfireDashboard("/hangfire", new Hangfire.DashboardOptions
{
    Authorization = new[] { new HangfireAllowAllFilter() }
});

// 10. Map endpoints
app.MapControllers();
app.MapHub<SignalHub>("/signalhub");

// 11. Fallback — only for routes that don't match any controller or static file
// Don't catch /analysis.html, /performance.html, etc. — those are real static files
app.MapFallback(context =>
{
    // If the request has an extension (e.g., .html, .js, .css), return 404
    // Only SPA-style routes (no extension) should fall back to index.html
    var path = context.Request.Path.Value ?? "";
    if (path.Contains('.'))
    {
        context.Response.StatusCode = 404;
        return Task.CompletedTask;
    }
    context.Response.Redirect("/index.html");
    return Task.CompletedTask;
});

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
        logger.LogError(ex, "Error during database migration/seeding. App will continue.");
    }
}

// ===== SCHEDULE HANGFIRE JOBS =====
try
{
    RecurringJob.AddOrUpdate<DailyDataFetcherJob>(
        "daily-data-fetcher",
        job => job.ExecuteAsync(),
        "30 10 * * 1-5"); // 4:00 PM IST (10:30 UTC) — after market close, daily candle is complete

    RecurringJob.AddOrUpdate<PerformanceDailyJob>(
        "performance-daily",
        job => job.ExecuteAsync(),
        "35 10 * * 1-5"); // 4:05 PM IST (10:35 UTC) — after DailyDataFetcher, summarize today's trades

    RecurringJob.AddOrUpdate<TradeMonitorJob>(
        "trade-monitor",
        job => job.ExecuteAsync(),
        "* 3-10 * * 1-5"); // Every minute during market hours (9:00-15:30 IST = 3:30-10:00 UTC)

    RecurringJob.AddOrUpdate<RegimeCalculatorJob>(
        "regime-calculator",
        job => job.ExecuteAsync(),
        "0 10 L * *"); // Last day of month at 3:30 PM IST (10:00 UTC)

    RecurringJob.AddOrUpdate<CandleBackfillJob>(
        "candle-backfill",
        job => job.ExecuteAsync(),
        "0 3 * * 1-5"); // 8:30 AM IST (3:00 UTC) weekdays - before market opens

    RecurringJob.AddOrUpdate<TOTPRefreshJob>(
        "totp-refresh",
        job => job.ExecuteAsync(),
        "*/5 3-10 * * 1-5"); // Every 5 minutes during market hours

    RecurringJob.AddOrUpdate<VIXLiveRefreshJob>(
        "vix-live-refresh",
        job => job.ExecuteAsync(),
        "* 3-10 * * 1-5"); // Every minute during market hours (9:00-15:30 IST = 3:30-10:00 UTC)

    RecurringJob.AddOrUpdate<VIXBackfillJob>(
        "vix-backfill",
        job => job.ExecuteAsync(),
        "50 3 * * 1-5"); // 9:20 AM IST (3:50 UTC) — after market opens, VIX starts updating
}
catch (Exception ex)
{
    Log.Error(ex, "Failed to register Hangfire recurring jobs. Jobs will not run until next restart.");
    // Don't crash the app — it can still serve API requests and dashboard without background jobs
}

// ===== FETCH EXPIRY DATA ON STARTUP =====
try
{
    var expiryService = app.Services.GetRequiredService<TradingCompanion.Infrastructure.External.AngelOne.ExpiryService>();
    await expiryService.RefreshExpiryDataAsync();
    Log.Information("Expiry data loaded from Angel One instrument master");
}
catch (Exception ex)
{
    Log.Warning(ex, "Failed to fetch expiry data on startup. Will retry via Hangfire job.");
}

// ===== START =====
Log.Information("TradingCompanion API starting...");
Log.Information("Environment: {Environment}", app.Environment.EnvironmentName);
Log.Information("Dashboard: /index.html | Swagger: /swagger | Hangfire: /hangfire");

await app.RunAsync();

public partial class Program { }

/// <summary>
/// Hangfire dashboard authorization filter that allows all requests.
/// For testing/personal use only. Add proper auth before commercial deployment.
/// </summary>
public class HangfireAllowAllFilter : Hangfire.Dashboard.IDashboardAuthorizationFilter
{
    public bool Authorize(Hangfire.Dashboard.DashboardContext context) => true;
}
