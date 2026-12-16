using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Products;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IProductSpecificationService
{
    Task<ProductSpecificationDto?> GetByIdAsync(long specId, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductSpecificationDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductSpecificationDto> UpsertAsync(long productId, UpsertProductSpecificationDto dto, CancellationToken cancellationToken = default);

    Task<bool> ReplaceProductSpecificationsAsync(
        long productId,
        IEnumerable<UpsertProductSpecificationDto> specifications,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long productId, long specId, UpsertProductSpecificationDto dto, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long productId, long specId, CancellationToken cancellationToken = default);
}
