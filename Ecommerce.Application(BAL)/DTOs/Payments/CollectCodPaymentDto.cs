using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Payments;

public class CollectCodPaymentDto
{
    /// <summary>
    /// Optional internal receipt or courier collection reference.
    /// Recorded in the audit trail only; Payments.ProviderReference remains NULL for cash.
    /// </summary>
    [MaxLength(200)]
    public string? CollectionReference { get; set; }

    [Required]
    [MaxLength(500)]
    public string Reason { get; set; } = "Cash collected on delivery.";
}
