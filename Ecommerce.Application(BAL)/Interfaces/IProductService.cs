using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IProductService
{
    Task<PublicProductDetailsDto?> GetByIdAsync(long productId);

    Task<ProductDto?> GetByIdForAdminAsync(long productId);

    Task<PublicProductDetailsDto?> GetBySlugAsync(string slug);

    Task<IEnumerable<ProductDto>> GetAllAsync();

    Task<IEnumerable<ProductDto>> GetActiveFilteredAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null);

    Task<PagedResult<ProductCardDto>> GetCatalogAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? inStock = null,
        string? sortBy = null,
        int pageNumber = 1,
        int pageSize = 12);

    Task<ProductDto> CreateAsync(CreateProductDto dto);

    Task<bool> UpdateAsync(long productId, UpdateProductDto dto);

    Task<bool> AdjustStockAsync(long productId, AdjustStockDto dto);

    Task<bool> SetActiveStatusAsync(long productId, bool isActive);

    Task<PublicProductDetailsDto?> GetDetailsByIdAsync(long productId);

    Task<ProductDetailsDto?> GetDetailsByIdForAdminAsync(long productId);
}