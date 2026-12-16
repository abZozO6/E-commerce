using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.CartItems;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface ICartItemService
{
    Task<IEnumerable<CartItemDto>> GetMyCartItemsAsync(long userId, CancellationToken cancellationToken = default);

    Task<IEnumerable<CartItemDetailsDto>> GetMyCartDetailsAsync(long userId, CancellationToken cancellationToken = default);

    Task<CartItemDto> AddItemAsync(long userId, AddCartItemDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateQuantityAsync(long userId, long cartItemId, UpdateCartItemQuantityDto dto, CancellationToken cancellationToken = default);

    Task<bool> RemoveItemAsync(long userId, long cartItemId, CancellationToken cancellationToken = default);

    Task<bool> ClearCartAsync(long userId, CancellationToken cancellationToken = default);
}
