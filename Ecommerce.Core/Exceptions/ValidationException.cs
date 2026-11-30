using System;

namespace Ecommerce.Core.Exceptions;

/// <summary>
/// Exception thrown when request validation fails (maps to HTTP 400).
/// Inherits from ArgumentException for backward compatibility.
/// </summary>
public class ValidationException : ArgumentException
{
    public ValidationException(string message) : base(message) { }

    public ValidationException(string message, string paramName) : base(message, paramName) { }

    public ValidationException(string message, Exception innerException) : base(message, innerException) { }
}
