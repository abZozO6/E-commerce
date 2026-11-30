using System;

namespace Ecommerce.Core.Exceptions;

/// <summary>
/// Exception thrown when an external payment provider fails, times out, or returns an error (maps to HTTP 502 Bad Gateway).
/// Captures external provider diagnostics for server-side logging while ensuring safe client responses.
/// </summary>
public class PaymentProviderException : Exception
{
    public string? ProviderErrorMessage { get; }

    public PaymentProviderException(string clientMessage, string? providerErrorMessage = null)
        : base(clientMessage)
    {
        ProviderErrorMessage = providerErrorMessage;
    }

    public PaymentProviderException(string clientMessage, Exception innerException, string? providerErrorMessage = null)
        : base(clientMessage, innerException)
    {
        ProviderErrorMessage = providerErrorMessage;
    }
}
