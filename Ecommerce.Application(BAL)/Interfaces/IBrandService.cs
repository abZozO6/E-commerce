using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Brands;

namespace Ecommerce.Application_BAL_.Interfaces;

/// <summary>
/// Defines business operations for managing brands.
/// </summary>
public interface IBrandService
{
    Task<IEnumerable<BrandDto>> GetAllActiveAsync(CancellationToken cancellationToken = default);

    Task<IEnumerable<BrandDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<BrandDto?> GetByIdAsync(long brandId, CancellationToken cancellationToken = default);

    Task<BrandDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

    Task<BrandDto> CreateAsync(CreateBrandDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long brandId, UpdateBrandDto dto, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long brandId, CancellationToken cancellationToken = default);
}
