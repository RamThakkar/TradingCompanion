using System.Text.Json.Serialization;

namespace TradingCompanion.API.Common.Responses;

/// <summary>
/// Standard API response wrapper. EVERY endpoint returns this exact shape.
/// Consumers can always expect: { success, statusCode, message, data, errors, traceId, timestamp }
/// </summary>
/// <typeparam name="T">Response data type</typeparam>
public class ApiResponse<T>
{
    /// <summary>Whether the request succeeded.</summary>
    public bool Success { get; init; }

    /// <summary>HTTP status code.</summary>
    public int StatusCode { get; init; }

    /// <summary>Human-readable message.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Response payload (null on error).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public T? Data { get; init; }

    /// <summary>Validation or error details (null on success).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ApiError>? Errors { get; init; }

    /// <summary>Correlation/trace ID for debugging.</summary>
    public string TraceId { get; init; } = string.Empty;

    /// <summary>UTC timestamp of the response.</summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Individual error detail (field-level validation or multi-error responses).
/// </summary>
public class ApiError
{
    /// <summary>Error code (machine-readable). e.g., "VALIDATION_FAILED", "NOT_FOUND"</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Human-readable error message.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Which field caused the error (null for general errors).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Field { get; init; }
}

/// <summary>
/// Factory methods for creating consistent API responses.
/// </summary>
public static class ApiResponseFactory
{
    public static ApiResponse<T> Success<T>(T data, string message = "Success", int statusCode = 200)
    {
        return new ApiResponse<T>
        {
            Success = true,
            StatusCode = statusCode,
            Message = message,
            Data = data,
            TraceId = GetTraceId(),
            Timestamp = DateTime.UtcNow
        };
    }

    public static ApiResponse<object?> Success(string message = "Success", int statusCode = 200)
    {
        return new ApiResponse<object?>
        {
            Success = true,
            StatusCode = statusCode,
            Message = message,
            TraceId = GetTraceId(),
            Timestamp = DateTime.UtcNow
        };
    }

    public static ApiResponse<object?> Error(
        string message,
        int statusCode = 400,
        string? errorCode = null,
        List<ApiError>? errors = null)
    {
        return new ApiResponse<object?>
        {
            Success = false,
            StatusCode = statusCode,
            Message = message,
            Errors = errors ?? (errorCode != null
                ? new List<ApiError> { new() { Code = errorCode, Message = message } }
                : null),
            TraceId = GetTraceId(),
            Timestamp = DateTime.UtcNow
        };
    }

    public static ApiResponse<object?> ValidationError(Dictionary<string, string[]> failures)
    {
        var errors = failures
            .SelectMany(f => f.Value.Select(msg => new ApiError
            {
                Code = "VALIDATION_FAILED",
                Message = msg,
                Field = f.Key
            }))
            .ToList();

        return new ApiResponse<object?>
        {
            Success = false,
            StatusCode = 422,
            Message = "One or more validation errors occurred",
            Errors = errors,
            TraceId = GetTraceId(),
            Timestamp = DateTime.UtcNow
        };
    }

    private static string GetTraceId()
    {
        // Uses the current Activity trace ID if available (set by correlation middleware)
        return System.Diagnostics.Activity.Current?.Id ?? Guid.NewGuid().ToString("N")[..16];
    }
}
