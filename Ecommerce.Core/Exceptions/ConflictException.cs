using System;

namespace Ecommerce.Core.Exceptions;

/// <summary>
/// Exception thrown when a resource conflict or duplicate state occurs (maps to HTTP 409).
/// Inherits from InvalidOperationException for backward compatibility.
/// </summary>
public class ConflictException : InvalidOperationException
{
    public ConflictException(string message) : base(message) { }

    public ConflictException(string message, Exception innerException) : base(message, innerException) { }
}
