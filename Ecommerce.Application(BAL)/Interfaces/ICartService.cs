using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Carts;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface ICartService
{
    Task<CartDto?> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<CartDto> GetOrCreateAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> TouchUpdatedAtAsync(long userId, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long userId, CancellationToken cancellationToken = default);
}
