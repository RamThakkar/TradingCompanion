using System.Diagnostics;

namespace TradingCompanion.API.Middleware;

/// <summary>
/// Lightweight request/response logging middleware.
/// Logs: method, path, status code, duration, correlation ID.
/// Does NOT log request/response bodies (performance + security).
/// </summary>
public class RequestLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestLoggingMiddleware> _logger;

    // Paths to skip logging (health checks, static files, SignalR)
    private static readonly string[] SkipPaths = { "/health", "/signalhub", "/hangfire" };

    public RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Skip noisy endpoints
        var path = context.Request.Path.Value ?? "";
        if (SkipPaths.Any(s => path.StartsWith(s, StringComparison.OrdinalIgnoreCase)))
        {
            await _next(context);
            return;
        }

        // Set correlation ID (from header or generate new)
        var correlationId = context.Request.Headers["X-Correlation-Id"].FirstOrDefault()
                            ?? Activity.Current?.Id
                            ?? Guid.NewGuid().ToString("N")[..16];

        context.Response.Headers["X-Correlation-Id"] = correlationId;
        context.Items["CorrelationId"] = correlationId;

        var stopwatch = Stopwatch.StartNew();

        try
        {
            await _next(context);
        }
        finally
        {
            stopwatch.Stop();

            var statusCode = context.Response.StatusCode;
            var level = statusCode >= 500 ? LogLevel.Error
                : statusCode >= 400 ? LogLevel.Warning
                : LogLevel.Information;

            _logger.Log(level,
                "HTTP {Method} {Path} → {StatusCode} in {Duration}ms | CorrelationId: {CorrelationId}",
                context.Request.Method,
                path,
                statusCode,
                stopwatch.ElapsedMilliseconds,
                correlationId);
        }
    }
}
