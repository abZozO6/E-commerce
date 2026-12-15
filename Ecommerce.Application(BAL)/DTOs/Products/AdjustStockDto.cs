using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Products;

public class AdjustStockDto : IValidatableObject
{
    public int QuantityChange { get; set; }

    [Required]
    [RegularExpression("^(Restock|Adjustment)$", ErrorMessage = "TransactionType must be 'Restock' or 'Adjustment'.")]
    public string TransactionType { get; set; } = "Restock";

    [MaxLength(500)]
    public string? Notes { get; set; }

    [Required]
    public string RowVersion { get; set; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (QuantityChange == 0)
        {
            yield return new ValidationResult(
                "Quantity change cannot be zero.",
                new[] { nameof(QuantityChange) });
        }

        if (TransactionType == "Restock" && QuantityChange < 0)
        {
            yield return new ValidationResult(
                "Restock transactions must increase stock.",
                new[] { nameof(QuantityChange) });
        }
    }
}
