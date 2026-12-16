using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Carts;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

/// <summary>
/// Handles cart operations and ensures carts belong to valid users.
/// </summary>
public class CartService : ICartService
{
    private readonly ICartRepository _cartRepository;
    private readonly IUserRepository _userRepository;

    public CartService(ICartRepository cartRepository, IUserRepository userRepository)
    {
        _cartRepository = cartRepository;
        _userRepository = userRepository;
    }

    public async Task<CartDto?> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        return cart is null ? null : MapToDto(cart);
    }

    public async Task<CartDto> GetOrCreateAsync(long userId, CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var cart = await _cartRepository.GetOrCreateByUserIdAsync(userId, cancellationToken);

        return MapToDto(cart);
    }

    public async Task<bool> TouchUpdatedAtAsync(long userId, CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            return false;

        return await _cartRepository.TouchUpdatedAtAsync(cart.CartId, cancellationToken);
    }

    public async Task<bool> DeleteAsync(long userId, CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        return await _cartRepository.DeleteByUserIdAsync(userId, cancellationToken);
    }

    private static CartDto MapToDto(Ecommerce.Core.Entities.Cart cart)
    {
        return new CartDto
        {
            CartId = cart.CartId,
            UserId = cart.UserId,
            CreatedAt = cart.CreatedAt,
            UpdatedAt = cart.UpdatedAt
        };
    }
}
