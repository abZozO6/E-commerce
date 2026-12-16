using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface IProductSpecificationRepository
{
    Task<ProductSpecification?> GetByIdAsync(long specId, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductSpecification>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<long> UpsertAsync(ProductSpecification spec, CancellationToken cancellationToken = default);

    Task<bool> ReplaceProductSpecificationsAsync(
        long productId,
        IEnumerable<ProductSpecification> specifications,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(ProductSpecification spec, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long specId, long productId, CancellationToken cancellationToken = default);
}
