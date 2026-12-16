using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface IProductImageRepository
{
    Task<ProductImage?> GetByIdAsync(long imageId, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductImage>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductImage?> GetMainImageByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(ProductImage image, CancellationToken cancellationToken = default);

    Task<bool> SetMainImageAsync(long imageId, long productId, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(ProductImage image, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long imageId, long productId, CancellationToken cancellationToken = default);
}
