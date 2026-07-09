using System.Text.Json.Serialization;

namespace TradingCompanion.BuildingBlocks.Responses;

/// <summary>
/// Standard API response wrapper. EVERY endpoint returns this shape.
/// Consumers always get: { success, statusCode, message, data, errors, traceId, timestamp }
/// </summary>
public record ApiResponse<T>
{
    public bool Success { get; init; }
    public int StatusCode { get; init; }
    public string Message { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public T? Data { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ApiError>? Errors { get; init; }

    public string TraceId { get; init; } = string.Empty;
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Individual error detail (field-level validation or multi-error responses).
/// </summary>
public record ApiError
{
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Field { get; init; }
}

/// <summary>
/// Factory methods for creating consistent API responses.
/// Use in controllers and middleware.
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
        => System.Diagnostics.Activity.Current?.Id ?? Guid.NewGuid().ToString("N")[..16];
}
