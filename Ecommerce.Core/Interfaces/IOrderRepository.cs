using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;

namespace Ecommerce.Core.Interfaces;

public interface IOrderRepository
{
    Task<Order?> GetByIdAsync(long orderId, CancellationToken cancellationToken = default);

    Task<IEnumerable<Order>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPagedByUserIdAsync(
        long userId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<Order>> GetAllAsync(string? status = null, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Order> Items, int TotalCount)> GetPagedAllAsync(
        string? status,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<long> CreateAsync(Order order, CancellationToken cancellationToken = default);

    Task<long> CreateOrderWithTransactionAsync(
        Order order,
        IEnumerable<OrderItem> items,
        IDictionary<long, byte[]> productRowVersions,
        long? cartIdToClear = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Customer cancellation: cancels an eligible unpaid Pending order belonging to the customer,
    /// restores stock, logs inventory return, and inserts a customer audit log record atomically.
    /// </summary>
    Task<OrderCancellationResult> CancelOrderWithTransactionAsync(long orderId, long userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Admin-only: validates the transition, updates order status, and inserts an audit log
    /// record — all in a single atomic transaction.
    /// Returns an <see cref="OrderStatusUpdateResult"/> describing the outcome;
    /// never throws for expected business rejections.
    /// </summary>
    Task<OrderStatusUpdateResult> AdminUpdateStatusAsync(
        long orderId,
        string newStatus,
        string reason,
        long adminUserId,
        CancellationToken cancellationToken = default);
}
