using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ecommerce.Core.Interfaces;
using Ecommerce.Core.Options;
using Microsoft.Extensions.Options;

namespace Ecommerce.Infrastructure_DAL_.Providers;

/// <summary>
/// Deterministic payment provider simulator.
/// Used in development and testing in lieu of a real payment gateway (Stripe, PayPal, etc.).
///
/// SIMULATOR RULES:
///   - Webhook signature: HMAC-SHA256 of the raw payload using <see cref="SimulatedPaymentOptions.WebhookSecret"/>
///   - Optional replay guard: X-Webhook-Timestamp (UTC Unix seconds) within ±5 minutes when provided
///
/// Gated to Development/Testing environments via <c>DependencyInjection.AddInfrastructure</c>.
/// </summary>
public sealed class SimulatedPaymentProvider : IPaymentProvider
{
    private const string BaseCheckoutUrl = "https://simulator.payments.local/checkout/";
    private static readonly TimeSpan WebhookTimestampTolerance = TimeSpan.FromMinutes(5);
    private readonly string _webhookSecret;

    public SimulatedPaymentProvider(IOptions<SimulatedPaymentOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();
        _webhookSecret = options.Value.WebhookSecret.Trim();
    }

    public string ProviderName => "Simulator";

    public Task<ProviderSessionResult> CreateSessionAsync(
        long orderId,
        decimal amount,
        string currency,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (orderId <= 0)
            throw new ArgumentOutOfRangeException(nameof(orderId));

        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount));

        ArgumentException.ThrowIfNullOrWhiteSpace(currency);

        var sessionId = $"SIM-{orderId}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

        return Task.FromResult(new ProviderSessionResult
        {
            Success = true,
            CheckoutUrl = $"{BaseCheckoutUrl}{sessionId}",
            ProviderSessionId = sessionId
        });
    }

    /// <summary>
    /// Verifies an HMAC-SHA256 webhook signature and parses the simulated payload.
    /// Expected payload format (plain text): <c>paymentId=&lt;id&gt;&amp;status=&lt;status&gt;&amp;ref=&lt;ref&gt;</c>
    /// Expected signature header format: <c>sha256=&lt;hex&gt;</c>
    /// </summary>
    public Task<ProviderNotificationResult> VerifyNotificationAsync(
        string payload,
        string signature,
        CancellationToken cancellationToken = default) =>
        VerifyNotificationAsync(payload, signature, timestampHeader: null, cancellationToken);

    /// <summary>
    /// Verifies an HMAC-SHA256 webhook signature and optional <c>X-Webhook-Timestamp</c> (UTC Unix seconds within ±5 minutes).
    /// </summary>
    public Task<ProviderNotificationResult> VerifyNotificationAsync(
        string payload,
        string signature,
        string? timestampHeader,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string signedContent = payload;

        if (!string.IsNullOrWhiteSpace(timestampHeader))
        {
            var trimmedTimestamp = timestampHeader.Trim();
            if (!long.TryParse(trimmedTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds))
                return Task.FromResult(Reject("Invalid webhook timestamp header."));

            DateTimeOffset timestampUtc;
            try
            {
                timestampUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
            catch (ArgumentOutOfRangeException)
            {
                return Task.FromResult(Reject("Invalid webhook timestamp header."));
            }

            if ((DateTimeOffset.UtcNow - timestampUtc).Duration() > WebhookTimestampTolerance)
                return Task.FromResult(Reject("Webhook timestamp is outside the allowed tolerance window."));

            signedContent = $"{trimmedTimestamp}.{payload}";
        }

        if (string.IsNullOrWhiteSpace(payload))
            return Task.FromResult(Reject("Payload is empty."));

        if (string.IsNullOrWhiteSpace(signature))
            return Task.FromResult(Reject("Signature is missing."));

        if (!VerifyHmac(signedContent, signature, _webhookSecret))
            return Task.FromResult(Reject("Webhook signature verification failed."));

        var fields = ParseQueryString(payload);

        if (!fields.TryGetValue("paymentId", out var paymentIdRaw) ||
            !long.TryParse(paymentIdRaw, out var paymentId))
            return Task.FromResult(Reject("Payload missing valid paymentId."));

        if (!fields.TryGetValue("status", out var status) || string.IsNullOrWhiteSpace(status))
            return Task.FromResult(Reject("Payload missing status."));

        fields.TryGetValue("ref", out var providerReference);

        return Task.FromResult(new ProviderNotificationResult
        {
            IsVerified = true,
            PaymentId = paymentId,
            ProviderReference = string.IsNullOrWhiteSpace(providerReference)
                ? null
                : providerReference.Trim(),
            Status = status.Trim()
        });
    }

    public Task<ProviderRefundResult> RefundAsync(
        string providerReference,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentException.ThrowIfNullOrWhiteSpace(providerReference);

        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount));

        var refundRef = $"REF-{providerReference}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

        return Task.FromResult(new ProviderRefundResult
        {
            Success = true,
            RefundReference = refundRef
        });
    }

    /// <summary>
    /// Generates a simulator webhook payload + its HMAC-SHA256 signature header value using the supplied secret.
    /// </summary>
    public static (string Payload, string SignatureHeader) BuildWebhookPayload(
        long paymentId,
        string status,
        string webhookSecret,
        string? providerReference = null)
    {
        if (string.IsNullOrWhiteSpace(webhookSecret))
            throw new ArgumentException("Webhook secret is required.", nameof(webhookSecret));

        var payload = $"paymentId={paymentId}&status={status}";

        if (!string.IsNullOrWhiteSpace(providerReference))
            payload += $"&ref={providerReference}";

        var signatureHeader = ComputeHmacHeader(payload, webhookSecret);
        return (payload, signatureHeader);
    }

    /// <summary>
    /// Generates a simulator webhook payload + timestamp header + HMAC-SHA256 signature bound to <c>{timestamp}.{payload}</c>.
    /// </summary>
    public static (string Payload, string SignatureHeader, string TimestampHeader) BuildTimestampedWebhookPayload(
        long paymentId,
        string status,
        string webhookSecret,
        string? providerReference = null,
        long? unixTimestampSeconds = null)
    {
        if (string.IsNullOrWhiteSpace(webhookSecret))
            throw new ArgumentException("Webhook secret is required.", nameof(webhookSecret));

        var payload = $"paymentId={paymentId}&status={status}";

        if (!string.IsNullOrWhiteSpace(providerReference))
            payload += $"&ref={providerReference}";

        var ts = (unixTimestampSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToString(CultureInfo.InvariantCulture);
        var signatureHeader = ComputeHmacHeader($"{ts}.{payload}", webhookSecret);
        return (payload, signatureHeader, ts);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static bool VerifyHmac(string payload, string signatureHeader, string webhookSecret)
    {
        if (!signatureHeader.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return false;

        var receivedHex = signatureHeader["sha256=".Length..].Trim();
        var expectedHeader = ComputeHmacHeader(payload, webhookSecret);
        var expectedHex = expectedHeader["sha256=".Length..];

        if (receivedHex.Length != expectedHex.Length)
            return false;

        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(receivedHex),
                Convert.FromHexString(expectedHex));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string ComputeHmacHeader(string payload, string webhookSecret)
    {
        var key = Encoding.UTF8.GetBytes(webhookSecret);
        var data = Encoding.UTF8.GetBytes(payload);
        var hash = HMACSHA256.HashData(key, data);
        return $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static Dictionary<string, string> ParseQueryString(string raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');

            if (eq <= 0)
                continue;

            var key = Uri.UnescapeDataString(part[..eq]);
            var val = Uri.UnescapeDataString(part[(eq + 1)..]);
            result[key] = val;
        }

        return result;
    }

    private static ProviderNotificationResult Reject(string reason) =>
        new() { IsVerified = false, ErrorMessage = reason };
}
