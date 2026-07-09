namespace TradingCompanion.API.Common.Exceptions;

/// <summary>
/// Base exception for all application-specific errors.
/// The global exception handler maps these to proper HTTP responses.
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

/// <summary>
/// Thrown when a requested resource does not exist.
/// Maps to HTTP 404 Not Found.
/// </summary>
public class NotFoundException : AppException
{
    public NotFoundException(string resource, object key)
        : base($"{resource} with key '{key}' was not found", "NOT_FOUND", 404)
    {
    }

    public NotFoundException(string message)
        : base(message, "NOT_FOUND", 404)
    {
    }
}

/// <summary>
/// Thrown when business validation fails (not field-level — that's FluentValidation).
/// Maps to HTTP 422 Unprocessable Entity.
/// </summary>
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

/// <summary>
/// Thrown when an operation conflicts with current state.
/// Maps to HTTP 409 Conflict.
/// </summary>
public class ConflictException : AppException
{
    public ConflictException(string message)
        : base(message, "CONFLICT", 409)
    {
    }
}

/// <summary>
/// Thrown when the caller is not authorized.
/// Maps to HTTP 401 Unauthorized.
/// </summary>
public class UnauthorizedException : AppException
{
    public UnauthorizedException(string message = "Authentication required")
        : base(message, "UNAUTHORIZED", 401)
    {
    }
}

/// <summary>
/// Thrown when an external service (Angel One, Redis, etc.) fails.
/// Maps to HTTP 502 Bad Gateway.
/// </summary>
public class ExternalServiceException : AppException
{
    public string ServiceName { get; }

    public ExternalServiceException(string serviceName, string message, Exception? inner = null)
        : base($"External service '{serviceName}' failed: {message}", "EXTERNAL_SERVICE_ERROR", 502, inner)
    {
        ServiceName = serviceName;
    }
}
