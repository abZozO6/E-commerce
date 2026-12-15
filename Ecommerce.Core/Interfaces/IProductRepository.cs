using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;

namespace Ecommerce.Core.Interfaces;

public interface IProductRepository
{
    Task<Product?> GetByIdAsync(long productId);

    Task<Product?> GetPublicByIdAsync(long productId);

    Task<Product?> GetBySlugAsync(string slug);

    Task<IEnumerable<Product>> GetAllAsync();

    Task<IEnumerable<Product>> GetActiveFilteredAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null);

    Task<(IReadOnlyList<ProductCatalogItem> Items, int TotalCount)> GetCatalogAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? inStock = null,
        ProductSortOption sortBy = ProductSortOption.Newest,
        int pageNumber = 1,
        int pageSize = 12);

    Task<bool> ExistsBySlugAsync(
        string slug,
        long? excludeProductId = null);

    Task<long> CreateAsync(Product product);

    Task<bool> UpdateWithRowVersionAsync(Product product);

    Task<bool> AdjustStockWithTransactionAsync(
        long productId,
        int quantityChange,
        string transactionType,
        string? notes,
        byte[] rowVersion);

    Task<bool> SetActiveStatusAsync(long productId, bool isActive);

    Task<ProductDetails?> GetDetailsByIdAsync(long productId, bool includeInactive = false);

    Task<ProductDetails?> GetPublicDetailsBySlugAsync(string slug);
}