using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface ICartRepository
{
    Task<Cart?> GetByIdAsync(long cartId, CancellationToken cancellationToken = default);

    Task<Cart?> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<Cart> GetOrCreateByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> TouchUpdatedAtAsync(long cartId, CancellationToken cancellationToken = default);

    Task<bool> DeleteByUserIdAsync(long userId, CancellationToken cancellationToken = default);
}
