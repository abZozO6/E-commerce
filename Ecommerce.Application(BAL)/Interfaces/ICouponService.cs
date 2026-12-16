using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Coupons;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface ICouponService
{
    Task<IEnumerable<CouponDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<CouponDto?> GetByIdAsync(long couponId, CancellationToken cancellationToken = default);

    Task<CouponDto?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(CreateCouponDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long couponId, UpdateCouponDto dto, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long couponId, CancellationToken cancellationToken = default);

    Task<CouponValidationDto> ValidateCouponAsync(string code, decimal orderAmount, CancellationToken cancellationToken = default);
}
