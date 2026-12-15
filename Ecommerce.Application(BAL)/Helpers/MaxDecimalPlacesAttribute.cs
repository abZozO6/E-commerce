using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.Helpers;

/// <summary>
/// Validates that a decimal value does not exceed the configured SQL Server scale.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class MaxDecimalPlacesAttribute : ValidationAttribute
{
    public int Scale { get; }

    public MaxDecimalPlacesAttribute(int scale = 2)
    {
        if (scale < 0)
            throw new ArgumentOutOfRangeException(nameof(scale));

        Scale = scale;
        ErrorMessage = $"Value cannot have more than {scale} decimal places.";
    }

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null)
            return ValidationResult.Success;

        if (value is not decimal dec)
            return new ValidationResult("Value must be a decimal number.");

        var normalized = dec / 1.00000000000000000000000000000m;
        int[] bits = decimal.GetBits(normalized);
        int actualScale = (bits[3] >> 16) & 0x7F;

        if (actualScale > Scale)
        {
            var memberName = validationContext.MemberName;
            return memberName is not null
                ? new ValidationResult(FormatErrorMessage(validationContext.DisplayName), new[] { memberName })
                : new ValidationResult(FormatErrorMessage(validationContext.DisplayName));
        }

        return ValidationResult.Success;
    }
}
