namespace TradingCompanion.BuildingBlocks.Exceptions;

/// <summary>
/// Base exception for all application-specific errors.
/// Global exception handlers map these to proper HTTP responses.
/// </summary>
public abstract class AppException : Exception
{
    public string ErrorCode { get; }
    public int StatusCode { get; }

    protected AppException(string message, string errorCode, int statusCode, Exception? inner = null)
        : base(message, inner)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }
}

/// <summary>Resource not found. Maps to HTTP 404.</summary>
public class NotFoundException : AppException
{
    public NotFoundException(string resource, object key)
        : base($"{resource} with key '{key}' was not found", "NOT_FOUND", 404) { }

    public NotFoundException(string message)
        : base(message, "NOT_FOUND", 404) { }
}

/// <summary>Business rule violation. Maps to HTTP 422.</summary>
public class BusinessValidationException : AppException
{
    public Dictionary<string, string[]> Failures { get; }

    public BusinessValidationException(string message)
        : base(message, "BUSINESS_RULE_VIOLATION", 422)
    {
        Failures = new Dictionary<string, string[]>();
    }

    public BusinessValidationException(Dictionary<string, string[]> failures)
        : base("One or more business rules were violated", "BUSINESS_RULE_VIOLATION", 422)
    {
        Failures = failures;
    }
}

/// <summary>State conflict. Maps to HTTP 409.</summary>
public class ConflictException : AppException
{
    public ConflictException(string message)
        : base(message, "CONFLICT", 409) { }
}

/// <summary>Authentication required. Maps to HTTP 401.</summary>
public class UnauthorizedException : AppException
{
    public UnauthorizedException(string message = "Authentication required")
        : base(message, "UNAUTHORIZED", 401) { }
}

/// <summary>Insufficient permissions. Maps to HTTP 403.</summary>
public class ForbiddenException : AppException
{
    public ForbiddenException(string message = "You do not have permission to perform this action")
        : base(message, "FORBIDDEN", 403) { }
}

/// <summary>External service failure. Maps to HTTP 502.</summary>
public class ExternalServiceException : AppException
{
    public string ServiceName { get; }

    public ExternalServiceException(string serviceName, string message, Exception? inner = null)
        : base($"External service '{serviceName}' failed: {message}", "EXTERNAL_SERVICE_ERROR", 502, inner)
    {
        ServiceName = serviceName;
    }
}

/// <summary>Rate limited. Maps to HTTP 429.</summary>
public class RateLimitedException : AppException
{
    public RateLimitedException(string message = "Too many requests. Please try again later.")
        : base(message, "RATE_LIMITED", 429) { }
}
