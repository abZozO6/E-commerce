using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Options;

/// <summary>
/// Configurable payment attempt expiration policy and background scan settings.
/// Bind from configuration section <c>"PaymentExpiration"</c>.
/// </summary>
public sealed class PaymentExpirationOptions
{
    public const string SectionName = "PaymentExpiration";

    /// <summary>Expiration duration in minutes for Card payments. Default: 15 minutes.</summary>
    public int CardMinutes { get; set; } = 15;

    /// <summary>Expiration duration in minutes for Wallet payments. Default: 15 minutes.</summary>
    public int WalletMinutes { get; set; } = 15;

    /// <summary>Expiration duration in hours for BankTransfer payments. Default: 24 hours.</summary>
    public int BankTransferHours { get; set; } = 24;

    /// <summary>Background worker polling interval in seconds. Default: 30 seconds.</summary>
    public int ScanIntervalSeconds { get; set; } = 30;

    /// <summary>Maximum number of expired pending payments processed per scan. Default: 100.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>
    /// Calculates the UTC expiration timestamp for a payment attempt based on the order's PaymentMethod.
    /// CashOnDelivery never expires and returns <c>null</c>.
    /// </summary>
    public DateTime? CalculateExpiresAtUtc(string paymentMethod, DateTime utcNow)
    {
        var normalized = Order.NormalizePaymentMethod(paymentMethod);

        return normalized switch
        {
            "Card"           => utcNow.AddMinutes(CardMinutes),
            "Wallet"         => utcNow.AddMinutes(WalletMinutes),
            "BankTransfer"   => utcNow.AddHours(BankTransferHours),
            "CashOnDelivery" => null,
            _                => throw new ArgumentException(
                                    $"Unsupported payment method '{paymentMethod}'.",
                                    nameof(paymentMethod))
        };
    }

    /// <summary>
    /// Validates that all configured durations and worker parameters are strictly positive.
    /// </summary>
    public void Validate()
    {
        if (CardMinutes <= 0)
            throw new InvalidOperationException("PaymentExpiration:CardMinutes must be greater than zero.");

        if (WalletMinutes <= 0)
            throw new InvalidOperationException("PaymentExpiration:WalletMinutes must be greater than zero.");

        if (BankTransferHours <= 0)
            throw new InvalidOperationException("PaymentExpiration:BankTransferHours must be greater than zero.");

        if (ScanIntervalSeconds <= 0)
            throw new InvalidOperationException("PaymentExpiration:ScanIntervalSeconds must be greater than zero.");

        if (BatchSize <= 0 || BatchSize > 10000)
            throw new InvalidOperationException("PaymentExpiration:BatchSize must be between 1 and 10000.");
    }
}
