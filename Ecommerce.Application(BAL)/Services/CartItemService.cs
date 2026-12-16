using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.CartItems;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

/// <summary>
/// Handles cart item operations and enforces cart ownership and product rules.
/// </summary>
public class CartItemService : ICartItemService
{
    private readonly ICartItemRepository _cartItemRepository;
    private readonly ICartRepository _cartRepository;
    private readonly IProductRepository _productRepository;
    private readonly IUserRepository _userRepository;

    public CartItemService(
        ICartItemRepository cartItemRepository,
        ICartRepository cartRepository,
        IProductRepository productRepository,
        IUserRepository userRepository)
    {
        _cartItemRepository = cartItemRepository
            ?? throw new ArgumentNullException(nameof(cartItemRepository));

        _cartRepository = cartRepository
            ?? throw new ArgumentNullException(nameof(cartRepository));

        _productRepository = productRepository
            ?? throw new ArgumentNullException(nameof(productRepository));

        _userRepository = userRepository
            ?? throw new ArgumentNullException(nameof(userRepository));
    }

    public async Task<IEnumerable<CartItemDto>> GetMyCartItemsAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            return Enumerable.Empty<CartItemDto>();

        var items = await _cartItemRepository.GetByCartIdAsync(cart.CartId, cancellationToken);

        return items.Select(MapToDto);
    }

    public async Task<CartItemDto> AddItemAsync(
        long userId,
        AddCartItemDto dto,
        CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        ArgumentNullException.ThrowIfNull(dto);

        ValidateId(dto.ProductId, nameof(dto.ProductId));

        if (dto.Quantity <= 0)
            throw new ArgumentException("Quantity must be greater than zero.", nameof(dto.Quantity));

        var product = await _productRepository.GetByIdAsync(dto.ProductId, cancellationToken);

        if (product is null)
            throw new KeyNotFoundException("Product was not found.");

        if (!product.IsActive || await _productRepository.GetPublicByIdAsync(dto.ProductId, cancellationToken) is null)
            throw new InvalidOperationException("Cannot add an inactive or unavailable product to the cart.");

        var cart = await _cartRepository.GetOrCreateByUserIdAsync(userId, cancellationToken);

        var existingItem = await _cartItemRepository.GetByCartAndProductAsync(
            cart.CartId,
            dto.ProductId,
            cancellationToken);

        int currentQuantity = existingItem?.Quantity ?? 0;
        int totalRequestedQuantity = checked(currentQuantity + dto.Quantity);

        if (totalRequestedQuantity > product.StockQuantity)
        {
            throw new InvalidOperationException(
                $"Insufficient stock. Available: {product.StockQuantity}, " +
                $"currently in your cart: {currentQuantity}.");
        }

        var cartItemId = await _cartItemRepository.AddOrIncrementAsync(
            new CartItem
            {
                CartId = cart.CartId,
                ProductId = dto.ProductId,
                Quantity = dto.Quantity
            },
            cancellationToken);

        var savedItem = await _cartItemRepository.GetByIdAsync(cartItemId, cancellationToken);

        if (savedItem is null)
            throw new InvalidOperationException("Cart item was saved but could not be retrieved.");

        return MapToDto(savedItem);
    }

    public async Task<bool> UpdateQuantityAsync(
        long userId,
        long cartItemId,
        UpdateCartItemQuantityDto dto,
        CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        ValidateId(cartItemId, nameof(cartItemId));

        ArgumentNullException.ThrowIfNull(dto);

        if (dto.Quantity <= 0)
            throw new ArgumentException("Quantity must be greater than zero.", nameof(dto.Quantity));

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            return false;

        var existingItem = await _cartItemRepository.GetByIdAsync(cartItemId, cancellationToken);

        if (existingItem is null || existingItem.CartId != cart.CartId)
            return false;

        var product = await _productRepository.GetByIdAsync(existingItem.ProductId, cancellationToken);

        if (product is null || !product.IsActive || await _productRepository.GetPublicByIdAsync(existingItem.ProductId, cancellationToken) is null)
            throw new InvalidOperationException("Product is no longer available.");

        if (dto.Quantity > product.StockQuantity)
        {
            throw new InvalidOperationException(
                $"Insufficient stock. Maximum available quantity is {product.StockQuantity}.");
        }

        return await _cartItemRepository.UpdateQuantityAsync(
            cartItemId,
            cart.CartId,
            dto.Quantity,
            cancellationToken);
    }

    public async Task<bool> RemoveItemAsync(
        long userId,
        long cartItemId,
        CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        ValidateId(cartItemId, nameof(cartItemId));

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            return false;

        return await _cartItemRepository.DeleteAsync(cartItemId, cart.CartId, cancellationToken);
    }

    public async Task<bool> ClearCartAsync(long userId, CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            return false;

        return await _cartItemRepository.ClearCartAsync(cart.CartId, cancellationToken);
    }

    public async Task<IEnumerable<CartItemDetailsDto>> GetMyCartDetailsAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            return Enumerable.Empty<CartItemDetailsDto>();

        var items = await _cartItemRepository.GetDetailsByCartIdAsync(cart.CartId, cancellationToken);

        return items.Select(item => new CartItemDetailsDto
        {
            CartItemId = item.CartItemId,
            CartId = item.CartId,
            ProductId = item.ProductId,
            Quantity = item.Quantity,
            AddedAt = item.AddedAt,
            ProductName = item.ProductName,
            UnitPrice = item.UnitPrice,
            ImageUrl = item.ImageUrl,
            IsAvailable = item.IsAvailable
        });
    }

    private static void ValidateId(long id, string paramName)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(paramName, $"Invalid {paramName}.");
    }

    private static CartItemDto MapToDto(CartItem item)
    {
        return new CartItemDto
        {
            CartItemId = item.CartItemId,
            CartId = item.CartId,
            ProductId = item.ProductId,
            Quantity = item.Quantity,
            AddedAt = item.AddedAt
        };
    }
}
