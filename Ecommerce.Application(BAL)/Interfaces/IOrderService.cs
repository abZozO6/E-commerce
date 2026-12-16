using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Orders;
using Ecommerce.Core.Enums;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IOrderService
{
    Task<IEnumerable<OrderDto>> GetMyOrdersAsync(long userId, CancellationToken cancellationToken = default);

    Task<PagedResult<OrderDto>> GetMyOrdersPagedAsync(
        long userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<OrderDto?> GetMyOrderByIdAsync(long orderId, long userId, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(long userId, CreateOrderDto dto, CancellationToken cancellationToken = default);

    Task<OrderCancellationResult> CancelMyOrderAsync(long orderId, long userId, CancellationToken cancellationToken = default);

    Task<IEnumerable<OrderDto>> GetAllOrdersAsync(string? status = null, CancellationToken cancellationToken = default);

    Task<PagedResult<OrderDto>> GetAllOrdersPagedAsync(
        string? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<OrderDto?> GetOrderByIdAsync(long orderId, CancellationToken cancellationToken = default);

    Task<OrderStatusUpdateResult> AdminUpdateStatusAsync(
        long orderId,
        long adminUserId,
        AdminUpdateOrderStatusDto dto,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<OrderStatusAuditLogDto>> GetAuditLogsAsync(long orderId, CancellationToken cancellationToken = default);
}
