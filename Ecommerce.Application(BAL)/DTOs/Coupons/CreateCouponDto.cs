using System.ComponentModel.DataAnnotations;
using Ecommerce.Application_BAL_.Helpers;

namespace Ecommerce.Application_BAL_.DTOs.Coupons;

public class CreateCouponDto : IValidatableObject
{
    [Required]
    [MaxLength(50)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [MaxLength(20)]
    [RegularExpression(@"^(?i)\s*(Percentage|Fixed)\s*$", ErrorMessage = "DiscountType must be 'Percentage' or 'Fixed'.")]
    public string DiscountType { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "9999999999999999.99")]
    [MaxDecimalPlaces(2)]
    public decimal DiscountValue { get; set; }

    [Range(typeof(decimal), "0", "9999999999999999.99")]
    [MaxDecimalPlaces(2)]
    public decimal MinOrderAmount { get; set; }

    [Range(typeof(decimal), "0.01", "9999999999999999.99")]
    [MaxDecimalPlaces(2)]
    public decimal? MaxDiscountAmount { get; set; }

    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    [Range(1, int.MaxValue)]
    public int? UsageLimit { get; set; }

    public bool IsActive { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        ValidateWindowAndDiscount(DiscountType, DiscountValue, StartsAt, ExpiresAt);

    internal static IEnumerable<ValidationResult> ValidateWindowAndDiscount(
        string? discountType,
        decimal discountValue,
        DateTimeOffset startsAt,
        DateTimeOffset expiresAt)
    {
        if (discountType?.Trim().Equals("Percentage", StringComparison.OrdinalIgnoreCase) == true &&
            discountValue > 100m)
        {
            yield return new ValidationResult(
                "Percentage discount cannot exceed 100.",
                new[] { nameof(DiscountValue) });
        }

        if (expiresAt <= startsAt)
        {
            yield return new ValidationResult(
                "Expiration date must be later than the start date.",
                new[] { nameof(ExpiresAt) });
        }
    }
}
