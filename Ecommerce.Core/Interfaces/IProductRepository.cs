using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;

namespace Ecommerce.Core.Interfaces;

public interface IProductRepository
{
    Task<Product?> GetByIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<long, Product>> GetByIdsAsync(
        IEnumerable<long> productIds,
        CancellationToken cancellationToken = default);

    Task<Product?> GetPublicByIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<Product?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

    Task<IEnumerable<Product>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Product> Items, int TotalCount)> GetPagedAllAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<Product>> GetActiveFilteredAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ProductCatalogItem> Items, int TotalCount)> GetCatalogAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? inStock = null,
        ProductSortOption sortBy = ProductSortOption.Newest,
        int pageNumber = 1,
        int pageSize = 12,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsBySlugAsync(
        string slug,
        long? excludeProductId = null,
        CancellationToken cancellationToken = default);

    Task<long> CreateAsync(Product product, CancellationToken cancellationToken = default);

    Task<bool> UpdateWithRowVersionAsync(Product product, CancellationToken cancellationToken = default);

    Task<bool> AdjustStockWithTransactionAsync(
        long productId,
        int quantityChange,
        string transactionType,
        string? notes,
        byte[] rowVersion,
        CancellationToken cancellationToken = default);

    Task<bool> SetActiveStatusAsync(long productId, bool isActive, CancellationToken cancellationToken = default);

    Task<ProductDetails?> GetDetailsByIdAsync(long productId, bool includeInactive = false, CancellationToken cancellationToken = default);

    Task<ProductDetails?> GetPublicDetailsBySlugAsync(string slug, CancellationToken cancellationToken = default);
}
