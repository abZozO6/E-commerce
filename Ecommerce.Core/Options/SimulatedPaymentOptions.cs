namespace Ecommerce.Core.Options;

/// <summary>
/// Configuration options for the development/testing <c>Simulator</c> payment provider.
/// Bind from configuration section <c>"PaymentProvider"</c>.
/// </summary>
public sealed class SimulatedPaymentOptions
{
    public const string SectionName = "PaymentProvider";

    /// <summary>
    /// Enables the simulated payment provider in Development or Testing environments.
    /// Must never be relied upon in Staging/Production without a real <c>IPaymentProvider</c>.
    /// </summary>
    public bool UseSimulator { get; set; }

    /// <summary>
    /// HMAC-SHA256 webhook signing secret (minimum 16 characters when simulator is enabled).
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    public void Validate()
    {
        var trimmed = WebhookSecret?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 16)
        {
            throw new InvalidOperationException(
                "PaymentProvider:WebhookSecret must be configured and at least 16 characters long when the simulated payment provider is enabled.");
        }
    }
}
