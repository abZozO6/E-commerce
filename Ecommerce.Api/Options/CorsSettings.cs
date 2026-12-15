using System;
using System.Collections.Generic;

namespace Ecommerce.API.Options;

/// <summary>
/// Configurable Cross-Origin Resource Sharing (CORS) settings.
/// Bind from configuration section <c>"Cors"</c>.
/// </summary>
public sealed class CorsSettings
{
    public const string SectionName = "Cors";
    public const string PolicyName = "FrontendCorsPolicy";

    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Validates that <see cref="AllowedOrigins"/> is non-empty and every entry is a strict
    /// HTTP/HTTPS origin (<c>scheme://host[:port]</c>) with no wildcards, paths, trailing slashes,
    /// userinfo, query strings, or fragments.
    /// </summary>
    public string[] Validate()
    {
        if (AllowedOrigins is null || AllowedOrigins.Length == 0)
        {
            throw new InvalidOperationException(
                "CORS configuration error: 'Cors:AllowedOrigins' must contain at least one explicit origin.");
        }

        var validated = new List<string>(AllowedOrigins.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawOrigin in AllowedOrigins)
        {
            if (string.IsNullOrWhiteSpace(rawOrigin))
            {
                throw new InvalidOperationException(
                    "CORS configuration error: 'Cors:AllowedOrigins' cannot contain empty or whitespace entries.");
            }

            if (rawOrigin != rawOrigin.Trim())
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' must not contain leading or trailing whitespace.");
            }

            if (rawOrigin.Contains('*', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: wildcard origin '{rawOrigin}' is not allowed.");
            }

            if (rawOrigin.Contains('?', StringComparison.Ordinal) ||
                rawOrigin.Contains('#', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' must not contain a query string or fragment.");
            }

            if (!Uri.TryCreate(rawOrigin, UriKind.Absolute, out var uri))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: '{rawOrigin}' is not a valid absolute origin URI.");
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' must use 'http' or 'https' scheme.");
            }

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' must not contain userinfo.");
            }

            if (string.IsNullOrWhiteSpace(uri.Host))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' must contain a valid host.");
            }

            if (uri.Port <= 0 || uri.Port > 65535)
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' contains an invalid port.");
            }

            var schemeDelimiterIndex = rawOrigin.IndexOf("://", StringComparison.Ordinal);
            if (schemeDelimiterIndex < 0 ||
                rawOrigin.IndexOf('/', schemeDelimiterIndex + 3) >= 0 ||
                !string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"CORS configuration error: origin '{rawOrigin}' must not contain a path or trailing slash.");
            }

            // Normalize to canonical browser Origin serialization (lowercase scheme/host, omit default :80/:443).
            var normalizedOrigin = uri.GetLeftPart(UriPartial.Authority);

            if (seen.Add(normalizedOrigin))
            {
                validated.Add(normalizedOrigin);
            }
        }

        return validated.ToArray();
    }
}
