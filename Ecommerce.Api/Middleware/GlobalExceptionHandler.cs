using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ecommerce.API.Middleware;

/// <summary>
/// Centralized ASP.NET Core exception handler implementing RFC 7807 ProblemDetails.
/// Enforces safe error responses in production without exposing stack traces, SQL queries, or internal provider details.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<GlobalExceptionHandler> _logger;
    private readonly IHostEnvironment _environment;

    public GlobalExceptionHandler(
        IProblemDetailsService problemDetailsService,
        ILogger<GlobalExceptionHandler> logger,
        IHostEnvironment environment)
    {
        _problemDetailsService = problemDetailsService
            ?? throw new ArgumentNullException(nameof(problemDetailsService));
        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));
        _environment = environment
            ?? throw new ArgumentNullException(nameof(environment));
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (statusCode, title, detail) = MapException(exception);

        // Server-side logging: 5xx as Error (with stack trace and diagnostics), 4xx as Warning
        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            if (exception is PaymentProviderException provEx && !string.IsNullOrWhiteSpace(provEx.ProviderErrorMessage))
            {
                _logger.LogError(
                    exception,
                    "Payment provider failure on {Method} {Path}. ProviderDiagnostics: {ProviderError}. TraceId: {TraceId}",
                    httpContext.Request.Method,
                    httpContext.Request.Path,
                    provEx.ProviderErrorMessage,
                    httpContext.TraceIdentifier);
            }
            else
            {
                _logger.LogError(
                    exception,
                    "Unhandled server exception {ExceptionType} on {Method} {Path}. TraceId: {TraceId}",
                    exception.GetType().Name,
                    httpContext.Request.Method,
                    httpContext.Request.Path,
                    httpContext.TraceIdentifier);
            }
        }
        else
        {
            _logger.LogWarning(
                exception,
                "Request failed with status {StatusCode} ({ExceptionType}) on {Method} {Path}. Detail: {Detail}. TraceId: {TraceId}",
                statusCode,
                exception.GetType().Name,
                httpContext.Request.Method,
                httpContext.Request.Path,
                detail,
                httpContext.TraceIdentifier);
        }

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path,
            Type = GetRfcType(statusCode)
        };

        // Attach traceId for correlation
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.ContentType = "application/problem+json";

        var wrote = await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problemDetails
        });

        if (!wrote)
        {
            await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);
        }

        return true;
    }

    private (int StatusCode, string Title, string Detail) MapException(Exception exception)
    {
        // 1. Database & Infrastructure Failures (inspect full inner exception chain) -> ALWAYS 500 (Never 409!)
        if (IsInfrastructureFailure(exception))
        {
            return (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                _environment.IsDevelopment()
                    ? "A database or infrastructure error occurred."
                    : "An unexpected error occurred. Please try again later.");
        }

        // 2. External Payment Provider Failures -> 502 Bad Gateway (Never 409, no provider error leaked)
        if (exception is PaymentProviderException)
        {
            return (
                StatusCodes.Status502BadGateway,
                "Bad Gateway",
                "The payment provider was unable to process the transaction. Please try again later.");
        }

        // 3. Forbidden (403): Authenticated user lacks permission
        if (exception is ForbiddenException forbiddenEx)
        {
            return (
                StatusCodes.Status403Forbidden,
                "Forbidden",
                SanitizeClientMessage(forbiddenEx.Message, "You do not have permission to access this resource."));
        }

        // Generic UnauthorizedAccessException represents access denied / permission failure in standard .NET -> 403 Forbidden
        if (exception is UnauthorizedAccessException unauthorizedAccessEx && exception is not UnauthorizedException)
        {
            return (
                StatusCodes.Status403Forbidden,
                "Forbidden",
                SanitizeClientMessage(unauthorizedAccessEx.Message, "You do not have permission to access this resource."));
        }

        // 4. Unauthorized (401): Missing or invalid authentication credentials
        if (exception is UnauthorizedException unauthorizedEx)
        {
            return (
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                SanitizeClientMessage(unauthorizedEx.Message, "Authentication credentials are missing or invalid."));
        }

        // 5. Validation / Bad Request (400)
        if (exception is ValidationException validationEx)
        {
            return (
                StatusCodes.Status400BadRequest,
                "Bad Request",
                SanitizeClientMessage(validationEx.Message, "Validation failed."));
        }

        if (exception is ArgumentNullException nullEx)
        {
            var msg = !string.IsNullOrWhiteSpace(nullEx.ParamName)
                ? $"The required parameter '{nullEx.ParamName}' was not provided."
                : "A required parameter was not provided.";
            return (StatusCodes.Status400BadRequest, "Bad Request", msg);
        }

        if (exception is ArgumentOutOfRangeException rangeEx)
        {
            var msg = !string.IsNullOrWhiteSpace(rangeEx.ParamName)
                ? $"The parameter '{rangeEx.ParamName}' is out of the valid range."
                : "A parameter is out of the valid range.";
            return (StatusCodes.Status400BadRequest, "Bad Request", msg);
        }

        if (exception is ArgumentException argEx)
        {
            return (
                StatusCodes.Status400BadRequest,
                "Bad Request",
                SanitizeClientMessage(argEx.Message, "Invalid argument provided."));
        }

        // 6. Not Found (404)
        if (exception is NotFoundException notFoundEx)
        {
            return (
                StatusCodes.Status404NotFound,
                "Not Found",
                SanitizeClientMessage(notFoundEx.Message, "The requested resource was not found."));
        }

        if (exception is KeyNotFoundException keyNotFoundEx)
        {
            return (
                StatusCodes.Status404NotFound,
                "Not Found",
                SanitizeClientMessage(keyNotFoundEx.Message, "The requested resource was not found."));
        }

        // 7. Conflict / Duplicate State (409)
        if (exception is ConflictException conflictEx)
        {
            return (
                StatusCodes.Status409Conflict,
                "Conflict",
                SanitizeClientMessage(conflictEx.Message, "A resource conflict occurred."));
        }

        if (exception is InvalidOperationException invalidOpEx)
        {
            return (
                StatusCodes.Status409Conflict,
                "Conflict",
                SanitizeClientMessage(invalidOpEx.Message, "The requested operation conflicts with the current resource state."));
        }

        // 8. Default / Unexpected Exception (500)
        return (
            StatusCodes.Status500InternalServerError,
            "Internal Server Error",
            _environment.IsDevelopment()
                ? exception.Message
                : "An unexpected error occurred. Please try again later.");
    }

    /// <summary>
    /// Traverses the complete inner exception chain safely up to a maximum depth
    /// to detect any nested SQL, database, connection, or timeout failures.
    /// </summary>
    private static bool IsInfrastructureFailure(Exception? ex)
    {
        var current = ex;
        var depth = 0;
        const int maxDepth = 20;

        while (current != null && depth++ < maxDepth)
        {
            if (current is SqlException or DbException or TimeoutException)
                return true;

            var source = current.Source ?? string.Empty;
            if (source.Contains("SqlClient", StringComparison.OrdinalIgnoreCase) ||
                source.Contains("System.Data", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var typeName = current.GetType().FullName ?? string.Empty;
            if (typeName.Contains("SqlException", StringComparison.OrdinalIgnoreCase) ||
                typeName.Contains("DbException", StringComparison.OrdinalIgnoreCase) ||
                typeName.Contains("SqlClient", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (current is AggregateException aggEx)
            {
                foreach (var inner in aggEx.InnerExceptions)
                {
                    if (IsInfrastructureFailure(inner))
                        return true;
                }
            }

            current = current.InnerException;
        }

        return false;
    }

    private static string SanitizeClientMessage(string? rawMessage, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
            return fallback;

        // Strip internal parameter name suffixes generated by .NET (e.g., " (Parameter 'x')")
        var cleaned = rawMessage;
        var paramIndex = cleaned.IndexOf(" (Parameter '", StringComparison.Ordinal);
        if (paramIndex >= 0)
        {
            cleaned = cleaned[..paramIndex].Trim();
        }

        // Defensive check: if message contains sensitive technical or database terms, return safe fallback
        if (ContainsSensitiveInformation(cleaned))
        {
            return fallback;
        }

        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    private static bool ContainsSensitiveInformation(string message)
    {
        var sensitivePatterns = new[]
        {
            "server=", "database=", "password=", "user id=", "connectionstring",
            "select ", "insert ", "update ", "delete from", "drop table", "exec ",
            "stack trace", "at line ", ".cs:line", "sqlexception", "exception of type"
        };

        foreach (var pattern in sensitivePatterns)
        {
            if (message.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string GetRfcType(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        StatusCodes.Status401Unauthorized => "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        StatusCodes.Status403Forbidden => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
        StatusCodes.Status404NotFound => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        StatusCodes.Status409Conflict => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        StatusCodes.Status502BadGateway => "https://tools.ietf.org/html/rfc9110#section-15.6.3",
        _ => "https://tools.ietf.org/html/rfc9110#section-15.6.1"
    };
}
