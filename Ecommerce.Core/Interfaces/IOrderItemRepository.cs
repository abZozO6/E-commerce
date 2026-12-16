using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface IOrderItemRepository
{
    Task<OrderItem?> GetByIdAsync(long orderItemId, CancellationToken cancellationToken = default);

    Task<IEnumerable<OrderItem>> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken = default);

    Task<IEnumerable<OrderItem>> GetByOrderIdsAsync(IEnumerable<long> orderIds, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(OrderItem item, CancellationToken cancellationToken = default);

    Task<bool> HasUserPurchasedProductAsync(long userId, long productId, CancellationToken cancellationToken = default);
}
