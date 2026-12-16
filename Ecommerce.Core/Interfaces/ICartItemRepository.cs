using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface ICartItemRepository
{
    Task<CartItem?> GetByIdAsync(long cartItemId, CancellationToken cancellationToken = default);

    Task<CartItem?> GetByCartAndProductAsync(long cartId, long productId, CancellationToken cancellationToken = default);

    Task<IEnumerable<CartItem>> GetByCartIdAsync(long cartId, CancellationToken cancellationToken = default);

    Task<long> AddOrIncrementAsync(CartItem item, CancellationToken cancellationToken = default);

    Task<bool> UpdateQuantityAsync(long cartItemId, long cartId, int newQuantity, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long cartItemId, long cartId, CancellationToken cancellationToken = default);

    Task<bool> ClearCartAsync(long cartId, CancellationToken cancellationToken = default);

    Task<IEnumerable<CartItemDetails>> GetDetailsByCartIdAsync(long cartId, CancellationToken cancellationToken = default);
}
