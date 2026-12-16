using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IProductService
{
    Task<PublicProductDetailsDto?> GetByIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductDto?> GetByIdForAdminAsync(long productId, CancellationToken cancellationToken = default);

    Task<PublicProductDetailsDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<PagedResult<ProductDto>> GetAllPagedAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductDto>> GetActiveFilteredAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ProductCardDto>> GetCatalogAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? inStock = null,
        string? sortBy = null,
        int pageNumber = 1,
        int pageSize = 12,
        CancellationToken cancellationToken = default);

    Task<ProductDto> CreateAsync(CreateProductDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long productId, UpdateProductDto dto, CancellationToken cancellationToken = default);

    Task<bool> AdjustStockAsync(long productId, AdjustStockDto dto, CancellationToken cancellationToken = default);

    Task<bool> SetActiveStatusAsync(long productId, bool isActive, CancellationToken cancellationToken = default);

    Task<PublicProductDetailsDto?> GetDetailsByIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductDetailsDto?> GetDetailsByIdForAdminAsync(long productId, CancellationToken cancellationToken = default);
}
