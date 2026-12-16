using System;

namespace Ecommerce.Application_BAL_.Helpers;

internal static class UrlValidationHelper
{
    public static string ValidateAbsoluteHttpUrl(string url, string fieldName, int maxLength = 1000)
    {
        if (string.IsNullOrWhiteSpace(url))
            throw new ArgumentException($"{fieldName} is required.");

        var normalized = url.Trim();

        if (normalized.Length > maxLength)
            throw new ArgumentException($"{fieldName} cannot exceed {maxLength} characters.");

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"{fieldName} must be a valid HTTP or HTTPS URL.");
        }

        return normalized;
    }
}
