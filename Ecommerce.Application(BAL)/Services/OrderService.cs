using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Orders;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ecommerce.Application_BAL_.Services;

/// <summary>
/// Handles order retrieval, checkout, status updates, and cancellation.
/// Authorization for administrator-only methods must also be enforced by the API.
/// </summary>
public class OrderService : IOrderService
{
    private readonly IOrderRepository _orderRepository;
    private readonly IOrderItemRepository _orderItemRepository;
    private readonly IUserRepository _userRepository;
    private readonly IAddressRepository _addressRepository;
    private readonly ICartRepository _cartRepository;
    private readonly ICartItemRepository _cartItemRepository;
    private readonly IProductRepository _productRepository;
    private readonly ICouponRepository _couponRepository;
    private readonly IOrderStatusAuditRepository _auditRepository;
    private readonly ILogger<OrderService> _logger;

    public OrderService(
        IOrderRepository orderRepository,
        IOrderItemRepository orderItemRepository,
        IUserRepository userRepository,
        IAddressRepository addressRepository,
        ICartRepository cartRepository,
        ICartItemRepository cartItemRepository,
        IProductRepository productRepository,
        ICouponRepository couponRepository,
        IOrderStatusAuditRepository auditRepository,
        ILogger<OrderService>? logger = null)
    {
        _orderRepository = orderRepository
            ?? throw new ArgumentNullException(nameof(orderRepository));
        _orderItemRepository = orderItemRepository
            ?? throw new ArgumentNullException(nameof(orderItemRepository));
        _userRepository = userRepository
            ?? throw new ArgumentNullException(nameof(userRepository));
        _addressRepository = addressRepository
            ?? throw new ArgumentNullException(nameof(addressRepository));
        _cartRepository = cartRepository
            ?? throw new ArgumentNullException(nameof(cartRepository));
        _cartItemRepository = cartItemRepository
            ?? throw new ArgumentNullException(nameof(cartItemRepository));
        _productRepository = productRepository
            ?? throw new ArgumentNullException(nameof(productRepository));
        _couponRepository = couponRepository
            ?? throw new ArgumentNullException(nameof(couponRepository));
        _auditRepository = auditRepository
            ?? throw new ArgumentNullException(nameof(auditRepository));
        _logger = logger ?? NullLogger<OrderService>.Instance;
    }

    public async Task<IEnumerable<OrderDto>> GetMyOrdersAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var orders = await _orderRepository.GetByUserIdAsync(userId, cancellationToken);
        return await MapOrdersToDtosAsync(orders, cancellationToken);
    }

    public async Task<PagedResult<OrderDto>> GetMyOrdersPagedAsync(
        long userId,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        PaginationHelper.Validate(pageNumber, pageSize);
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var (items, totalCount) = await _orderRepository.GetPagedByUserIdAsync(
            userId, pageNumber, pageSize, cancellationToken);
        var dtos = await MapOrdersToDtosAsync(items, cancellationToken);
        return PaginationHelper.ToPagedResult(dtos, totalCount, pageNumber, pageSize);
    }

    public async Task<OrderDto?> GetMyOrderByIdAsync(
        long orderId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));
        ValidateId(userId, nameof(userId));
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        var order = await _orderRepository.GetByIdAsync(orderId, cancellationToken);

        if (order is null || order.UserId != userId)
            return null;

        return await MapToDtoAsync(order, cancellationToken);
    }

    public async Task<IEnumerable<OrderDto>> GetAllOrdersAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var orders = await _orderRepository.GetAllAsync(status, cancellationToken);
        return await MapOrdersToDtosAsync(orders, cancellationToken);
    }

    public async Task<PagedResult<OrderDto>> GetAllOrdersPagedAsync(
        string? status = null,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationHelper.Validate(pageNumber, pageSize);

        var (items, totalCount) = await _orderRepository.GetPagedAllAsync(
            status, pageNumber, pageSize, cancellationToken);
        var dtos = await MapOrdersToDtosAsync(items, cancellationToken);
        return PaginationHelper.ToPagedResult(dtos, totalCount, pageNumber, pageSize);
    }

    public async Task<OrderDto?> GetOrderByIdAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));

        var order = await _orderRepository.GetByIdAsync(orderId, cancellationToken);
        return order is null ? null : await MapToDtoAsync(order, cancellationToken);
    }

    public async Task<long> CreateAsync(
        long userId,
        CreateOrderDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateId(userId, nameof(userId));
        ArgumentNullException.ThrowIfNull(dto);
        ValidateId(dto.AddressId, nameof(dto.AddressId));

        if (string.IsNullOrWhiteSpace(dto.PaymentMethod))
            throw new ArgumentException("Payment method is required.", nameof(dto));

        var normalizedPaymentMethod = Order.NormalizePaymentMethod(dto.PaymentMethod);
        if (!Order.IsAllowedPaymentMethod(normalizedPaymentMethod))
            throw new ArgumentException(
                $"Unsupported payment method '{dto.PaymentMethod}'. Supported values: Card, Wallet, BankTransfer, CashOnDelivery.",
                nameof(dto));

        var user = await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        if (string.IsNullOrWhiteSpace(user.FullName))
            throw new InvalidOperationException("The user's full name is required to create an order.");

        var address = await _addressRepository.GetByIdAsync(dto.AddressId, cancellationToken);

        if (address is null || address.UserId != userId)
            throw new KeyNotFoundException("Shipping address was not found.");

        var cart = await _cartRepository.GetByUserIdAsync(userId, cancellationToken);

        if (cart is null)
            throw new InvalidOperationException("Your cart is empty.");

        var cartItems = (await _cartItemRepository.GetByCartIdAsync(cart.CartId, cancellationToken)).ToList();

        if (cartItems.Count == 0)
            throw new InvalidOperationException("Your cart is empty.");

        var orderItems = new List<OrderItem>(cartItems.Count);
        var productRowVersions = new Dictionary<long, byte[]>(cartItems.Count);
        var productsById = await _productRepository.GetByIdsAsync(
            cartItems.Select(ci => ci.ProductId),
            cancellationToken);

        foreach (var cartItem in cartItems)
        {
            if (cartItem.Quantity <= 0)
                throw new InvalidOperationException("The cart contains an invalid quantity.");

            if (!productsById.TryGetValue(cartItem.ProductId, out var product) || !product.IsActive)
                throw new InvalidOperationException($"Product with ID {cartItem.ProductId} is unavailable.");

            if (product.StockQuantity < cartItem.Quantity)
                throw new InvalidOperationException($"Insufficient stock for product '{product.Name}'.");

            if (product.RowVersion is null || product.RowVersion.Length == 0)
                throw new InvalidOperationException($"Could not verify the current version of product '{product.Name}'.");

            orderItems.Add(new OrderItem
            {
                ProductId = product.ProductId,
                ProductName = product.Name,
                SKU = product.SKU,
                UnitPrice = product.Price,
                Quantity = cartItem.Quantity,
                LineTotal = product.Price * cartItem.Quantity
            });

            productRowVersions.Add(product.ProductId, product.RowVersion);
        }

        long? couponId = null;

        if (!string.IsNullOrWhiteSpace(dto.CouponCode))
        {
            var normalizedCode = dto.CouponCode.Trim().ToUpperInvariant();
            var coupon = await _couponRepository.GetByCodeAsync(normalizedCode, cancellationToken);

            if (coupon is null)
                throw new InvalidOperationException("This coupon is invalid or cannot be applied.");

            couponId = coupon.CouponId;
        }

        var order = new Order
        {
            OrderNumber = Guid.NewGuid(),
            UserId = userId,
            CouponId = couponId,
            Status = "Pending",
            PaymentStatus = "Pending",
            PaymentMethod = normalizedPaymentMethod,
            Subtotal = orderItems.Sum(x => x.UnitPrice * x.Quantity),
            DiscountAmount = 0,
            ShippingCost = 0,
            ShippingFullName = user.FullName,
            ShippingPhone = address.Phone,
            ShippingCity = address.City,
            ShippingStreet = address.Street,
            ShippingBuildingDetails = address.BuildingDetails
        };

        var orderId = await _orderRepository.CreateOrderWithTransactionAsync(
            order,
            orderItems,
            productRowVersions,
            cart.CartId,
            cancellationToken);

        if (Order.IsCashOnDelivery(normalizedPaymentMethod))
        {
            _logger.LogInformation(
                "Created COD order {OrderId} for user {UserId} with atomic Pending COD payment.",
                orderId,
                userId);
        }

        return orderId;
    }

    public async Task<OrderCancellationResult> CancelMyOrderAsync(
        long orderId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));
        ValidateId(userId, nameof(userId));
        await UserValidationHelper.EnsureActiveUserAsync(_userRepository, userId, cancellationToken);

        return await _orderRepository.CancelOrderWithTransactionAsync(orderId, userId, cancellationToken);
    }

    private async Task<IReadOnlyList<OrderDto>> MapOrdersToDtosAsync(
        IEnumerable<Order> orders,
        CancellationToken cancellationToken)
    {
        var orderList = orders.ToList();
        if (orderList.Count == 0)
            return [];

        var allItems = await _orderItemRepository.GetByOrderIdsAsync(
            orderList.Select(o => o.OrderId),
            cancellationToken);

        var itemsByOrderId = allItems.ToLookup(item => item.OrderId);

        return orderList
            .Select(order => MapToDto(order, itemsByOrderId[order.OrderId]))
            .ToList();
    }

    private async Task<OrderDto> MapToDtoAsync(Order order, CancellationToken cancellationToken)
    {
        var items = await _orderItemRepository.GetByOrderIdAsync(order.OrderId, cancellationToken);
        return MapToDto(order, items);
    }

    private static OrderDto MapToDto(Order order, IEnumerable<OrderItem> items)
    {
        return new OrderDto
        {
            OrderId = order.OrderId,
            OrderNumber = order.OrderNumber,
            UserId = order.UserId,
            CouponId = order.CouponId,
            Status = order.Status,
            PaymentStatus = order.PaymentStatus,
            PaymentMethod = order.PaymentMethod,
            Subtotal = order.Subtotal,
            DiscountAmount = order.DiscountAmount,
            ShippingCost = order.ShippingCost,
            TotalAmount = order.TotalAmount,
            ShippingFullName = order.ShippingFullName,
            ShippingPhone = order.ShippingPhone,
            ShippingCity = order.ShippingCity,
            ShippingStreet = order.ShippingStreet,
            ShippingBuildingDetails = order.ShippingBuildingDetails,
            CreatedAt = order.CreatedAt,
            Items = items.Select(item => new OrderItemDto
            {
                OrderItemId = item.OrderItemId,
                ProductId = item.ProductId,
                ProductName = item.ProductName,
                SKU = item.SKU,
                UnitPrice = item.UnitPrice,
                Quantity = item.Quantity,
                LineTotal = item.LineTotal
            }).ToList()
        };
    }

    private static void ValidateId(long id, string parameterName)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(parameterName, "ID must be greater than zero.");
    }

    public async Task<OrderStatusUpdateResult> AdminUpdateStatusAsync(
        long orderId,
        long adminUserId,
        AdminUpdateOrderStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));
        ValidateId(adminUserId, nameof(adminUserId));
        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(dto.NewStatus))
            throw new ArgumentException("New status is required.", nameof(dto.NewStatus));

        var newStatus = Order.NormalizeStatus(dto.NewStatus);
        var reason = string.IsNullOrWhiteSpace(dto.Reason)
            ? "Status updated by administrator."
            : dto.Reason.Trim();

        return await _orderRepository.AdminUpdateStatusAsync(
            orderId,
            newStatus,
            reason,
            adminUserId,
            cancellationToken);
    }

    public async Task<IEnumerable<OrderStatusAuditLogDto>> GetAuditLogsAsync(
        long orderId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(orderId, nameof(orderId));

        var logs = await _auditRepository.GetByOrderIdAsync(orderId, cancellationToken);

        return logs.Select(log => new OrderStatusAuditLogDto
        {
            AuditLogId = log.AuditLogId,
            OrderId = log.OrderId,
            AdminUserId = log.AdminUserId,
            CustomerUserId = log.CustomerUserId,
            OldStatus = log.OldStatus,
            NewStatus = log.NewStatus,
            Reason = log.Reason,
            ChangedAt = log.ChangedAt
        });
    }
}
