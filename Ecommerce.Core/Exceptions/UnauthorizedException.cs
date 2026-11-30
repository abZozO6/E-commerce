using System;

namespace Ecommerce.Core.Exceptions;

/// <summary>
/// Exception thrown when authentication is missing or invalid (maps to HTTP 401).
/// Inherits from UnauthorizedAccessException for backward compatibility.
/// </summary>
public class UnauthorizedException : UnauthorizedAccessException
{
    public UnauthorizedException(string message) : base(message) { }

    public UnauthorizedException(string message, Exception innerException) : base(message, innerException) { }
}
