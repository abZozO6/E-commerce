using System;

namespace Ecommerce.Core.Exceptions;

/// <summary>
/// Exception thrown when an authenticated user is forbidden from accessing a resource (maps to HTTP 403).
/// Inherits from UnauthorizedAccessException for backward compatibility with existing security checks.
/// </summary>
public class ForbiddenException : UnauthorizedAccessException
{
    public ForbiddenException(string message) : base(message) { }

    public ForbiddenException(string message, Exception innerException) : base(message, innerException) { }
}
