using Ecommerce.Core.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Ecommerce.Core.Interfaces
{
    public interface IBrandRepository
    {
        Task<IEnumerable<Brand>> GetAllActiveAsync(CancellationToken cancellationToken = default);

        Task<IEnumerable<Brand>> GetAllAsync(CancellationToken cancellationToken = default);

        Task<Brand?> GetByIdAsync(long brandId, CancellationToken cancellationToken = default);

        Task<Brand?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

        Task<bool> ExistsByNameOrSlugAsync(string name, string slug, long? excludeBrandId = null, CancellationToken cancellationToken = default);

        Task<long> CreateAsync(Brand brand, CancellationToken cancellationToken = default);

        Task<bool> UpdateAsync(Brand brand, CancellationToken cancellationToken = default);

        Task<bool> DeleteAsync(long brandId, CancellationToken cancellationToken = default);
    }
}
