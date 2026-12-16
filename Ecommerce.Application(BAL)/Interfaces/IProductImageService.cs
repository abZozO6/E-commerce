using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Products;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IProductImageService
{
    Task<ProductImageDto?> GetByIdAsync(long imageId, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductImageDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductImageDto?> GetMainImageByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductImageDto> CreateAsync(long productId, CreateProductImageDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long productId, long imageId, UpdateProductImageDto dto, CancellationToken cancellationToken = default);

    Task<bool> SetMainImageAsync(long productId, long imageId, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long productId, long imageId, CancellationToken cancellationToken = default);
}
