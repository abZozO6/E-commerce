using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Helpers;

/// <summary>
/// Shared pure domain calculator for coupon validity window checks and discount math.
/// Used identically by both application validation (<c>CouponService</c>) and transactional checkout (<c>OrderRepository</c>).
/// </summary>
public static class CouponDiscountCalculator
{
    public static bool IsWithinValidityWindow(DateTime startsAt, DateTime expiresAt, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var startsAtUtc = DateTime.SpecifyKind(startsAt, DateTimeKind.Utc);
        var expiresAtUtc = DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc);

        return now >= startsAtUtc && now <= expiresAtUtc;
    }

    public static decimal CalculateDiscount(Coupon coupon, decimal orderAmount)
    {
        ArgumentNullException.ThrowIfNull(coupon);

        return CalculateDiscount(
            coupon.DiscountType,
            coupon.DiscountValue,
            coupon.MaxDiscountAmount,
            orderAmount);
    }

    public static decimal CalculateDiscount(
        string? discountType,
        decimal discountValue,
        decimal? maxDiscountAmount,
        decimal orderAmount)
    {
        if (orderAmount < 0)
            throw new InvalidOperationException("Order amount cannot be negative.");

        if (discountValue <= 0)
            throw new InvalidOperationException("Coupon discount value must be greater than zero.");

        if (string.IsNullOrWhiteSpace(discountType))
            throw new InvalidOperationException("Unsupported coupon discount type.");

        var normalizedType = discountType.Trim();
        decimal discountAmount;

        if (normalizedType.Equals("Percentage", StringComparison.OrdinalIgnoreCase))
        {
            if (discountValue > 100)
                throw new InvalidOperationException("Percentage discount cannot exceed 100.");

            discountAmount = orderAmount * discountValue / 100m;
        }
        else if (normalizedType.Equals("Fixed", StringComparison.OrdinalIgnoreCase))
        {
            discountAmount = discountValue;
        }
        else
        {
            throw new InvalidOperationException("Unsupported coupon discount type.");
        }

        if (maxDiscountAmount.HasValue)
        {
            // Align with SQL CHECK constraint CK_Coupons_MaxDiscount: [MaxDiscountAmount] IS NULL OR [MaxDiscountAmount] >= 0.
            if (maxDiscountAmount.Value < 0)
                throw new InvalidOperationException("Maximum discount amount cannot be negative.");

            discountAmount = Math.Min(discountAmount, maxDiscountAmount.Value);
        }

        // A discount must never exceed the order subtotal/amount.
        discountAmount = Math.Min(discountAmount, orderAmount);

        return decimal.Round(
            discountAmount,
            2,
            MidpointRounding.AwayFromZero);
    }
}
