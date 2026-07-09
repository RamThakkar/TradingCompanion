using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using TradingCompanion.BuildingBlocks.Exceptions;
using TradingCompanion.BuildingBlocks.Responses;

namespace TradingCompanion.API.Middleware;

/// <summary>
/// Global exception handler. Catches ALL unhandled exceptions and returns
/// a standardized ApiResponse with the correct HTTP status code.
/// 
/// Exception → Status Code mapping:
///   NotFoundException           → 404
///   BusinessValidationException → 422
///   ValidationException (Fluent)→ 422
///   ConflictException           → 409
///   UnauthorizedException       → 401
///   ExternalServiceException    → 502
///   OperationCanceledException  → 499 (client disconnected)
///   Any other Exception         → 500
///   
/// In Production: stack traces and internal details are NEVER exposed.
/// In Development: full exception details are included for debugging.
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        var (statusCode, errorCode, message, errors) = MapException(exception);

        // Log with appropriate level
        LogException(exception, statusCode, context);

        // Build response
        var response = new ApiResponse<object?>
        {
            Success = false,
            StatusCode = statusCode,
            Message = message,
            Errors = errors,
            TraceId = System.Diagnostics.Activity.Current?.Id ?? context.TraceIdentifier,
            Timestamp = DateTime.UtcNow
        };

        // In Development, include exception details for debugging
        if (_environment.IsDevelopment() && statusCode >= 500)
        {
            response = response with
            {
                Errors = new List<ApiError>
                {
                    new()
                    {
                        Code = errorCode,
                        Message = $"{exception.GetType().Name}: {exception.Message}"
                    }
                }
            };
        }

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = statusCode;

        await context.Response.WriteAsync(JsonSerializer.Serialize(response, JsonOptions));
    }

    private static (int StatusCode, string ErrorCode, string Message, List<ApiError>? Errors) MapException(Exception ex)
    {
        return ex switch
        {
            // App-specific exceptions
            NotFoundException nf => (404, "NOT_FOUND", nf.Message, null),

            BusinessValidationException bv => (422, "BUSINESS_RULE_VIOLATION", bv.Message,
                bv.Failures.Any()
                    ? bv.Failures.SelectMany(f => f.Value.Select(msg => new ApiError { Code = "BUSINESS_RULE_VIOLATION", Message = msg, Field = f.Key })).ToList()
                    : null),

            ConflictException cf => (409, "CONFLICT", cf.Message, null),

            UnauthorizedException ua => (401, "UNAUTHORIZED", ua.Message, null),

            ExternalServiceException es => (502, "EXTERNAL_SERVICE_ERROR", es.Message, null),

            // FluentValidation
            ValidationException ve => (422, "VALIDATION_FAILED", "One or more validation errors occurred",
                ve.Errors.Select(e => new ApiError { Code = "VALIDATION_FAILED", Message = e.ErrorMessage, Field = e.PropertyName }).ToList()),

            // Standard .NET exceptions
            ArgumentException ae => (400, "BAD_REQUEST", ae.Message, null),

            OperationCanceledException => (499, "CLIENT_DISCONNECTED", "Request was cancelled by the client", null),

            TimeoutException => (504, "TIMEOUT", "The operation timed out", null),

            // Everything else → 500
            _ => (500, "INTERNAL_ERROR", "An unexpected error occurred. Please try again later.", null)
        };
    }

    private void LogException(Exception exception, int statusCode, HttpContext context)
    {
        var path = context.Request.Path;
        var method = context.Request.Method;

        if (statusCode >= 500)
        {
            _logger.LogError(exception,
                "Unhandled exception: {Method} {Path} → {StatusCode} | {ExceptionType}: {Message}",
                method, path, statusCode, exception.GetType().Name, exception.Message);
        }
        else if (statusCode == 499)
        {
            _logger.LogDebug("Request cancelled: {Method} {Path}", method, path);
        }
        else
        {
            _logger.LogWarning(
                "Handled exception: {Method} {Path} → {StatusCode} | {ExceptionType}: {Message}",
                method, path, statusCode, exception.GetType().Name, exception.Message);
        }
    }
}
