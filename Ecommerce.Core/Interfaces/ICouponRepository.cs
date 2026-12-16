using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface ICouponRepository
{
    Task<Coupon?> GetByIdAsync(long couponId, CancellationToken cancellationToken = default);

    Task<Coupon?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);

    Task<IEnumerable<Coupon>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<int> GetUsageCountAsync(long couponId, CancellationToken cancellationToken = default);

    Task<bool> ExistsByCodeAsync(string code, long? excludeCouponId = null, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(Coupon coupon, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(Coupon coupon, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long couponId, CancellationToken cancellationToken = default);
}
