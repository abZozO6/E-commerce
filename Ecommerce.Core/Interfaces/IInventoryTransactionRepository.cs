using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface IInventoryTransactionRepository
{
    Task<InventoryTransaction?> GetByIdAsync(long transactionId, CancellationToken cancellationToken = default);

    Task<IEnumerable<InventoryTransaction>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<InventoryTransaction> Items, int TotalCount)> GetPagedByProductIdAsync(
        long productId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<InventoryTransaction>> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(InventoryTransaction transaction, CancellationToken cancellationToken = default);
}
