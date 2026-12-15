using System.ComponentModel.DataAnnotations;
using Ecommerce.Application_BAL_.Helpers;

namespace Ecommerce.Application_BAL_.DTOs.Coupons;

public class UpdateCouponDto : IValidatableObject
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

    public bool IsActive { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        CreateCouponDto.ValidateWindowAndDiscount(DiscountType, DiscountValue, StartsAt, ExpiresAt);
}
