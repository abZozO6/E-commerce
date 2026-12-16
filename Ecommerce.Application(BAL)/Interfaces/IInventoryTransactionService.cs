using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Inventory;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IInventoryTransactionService
{
    Task<InventoryTransactionDto?> GetByIdAsync(long transactionId, CancellationToken cancellationToken = default);

    Task<IEnumerable<InventoryTransactionDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<PagedResult<InventoryTransactionDto>> GetPagedByProductIdAsync(
        long productId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<InventoryTransactionDto>> GetByOrderIdAsync(long orderId, CancellationToken cancellationToken = default);
}
