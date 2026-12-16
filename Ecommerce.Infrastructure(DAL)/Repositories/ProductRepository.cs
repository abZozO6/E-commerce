using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Data.SqlClient;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class ProductRepository : IProductRepository
{
    private const string PublicVisibilityCondition = """
        p.IsActive = 1
        AND c.IsDeleted = 0
        AND c.IsActive = 1
        AND (p.BrandId IS NULL OR (b.IsDeleted = 0 AND b.IsActive = 1))
        """;

    private const string CatalogBaseFrom = """
        FROM dbo.Products p
        INNER JOIN dbo.Categories c
            ON p.CategoryId = c.CategoryId
        LEFT JOIN dbo.Brands b
            ON p.BrandId = b.BrandId
        """;

    private const string CatalogFilterWhere = $"""
        WHERE {PublicVisibilityCondition}
          AND (@CategoryId IS NULL OR p.CategoryId = @CategoryId)
          AND (@BrandId IS NULL OR p.BrandId = @BrandId)
          AND (
                @SearchTerm IS NULL
                OR p.Name LIKE @SearchPattern ESCAPE '\'
                OR p.SKU = @SearchTerm
              )
          AND (@MinPrice IS NULL OR p.Price >= @MinPrice)
          AND (@MaxPrice IS NULL OR p.Price <= @MaxPrice)
          AND (
                @InStock IS NULL
                OR (@InStock = 1 AND p.StockQuantity > 0)
                OR (@InStock = 0 AND p.StockQuantity <= 0)
              )
        """;

    private readonly IDbConnectionFactory _connectionFactory;

    private static readonly HashSet<string> AllowedTransactionTypes =
    [
        "Restock",
        "Sale",
        "Return",
        "Adjustment"
    ];

    public ProductRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<Product?> GetByIdAsync(long productId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ProductId, CategoryId, BrandId, Name, Slug, SKU, Description,
                   Price, StockQuantity, WarrantyMonths, IsActive, CreatedAt, RowVersion
            FROM dbo.Products
            WHERE ProductId = @ProductId;
            """;

        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyDictionary<long, Product>> GetByIdsAsync(
        IEnumerable<long> productIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(productIds);

        var distinctIds = productIds.Where(id => id > 0).Distinct().ToList();
        if (distinctIds.Count == 0)
            return new Dictionary<long, Product>();

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ProductId, CategoryId, BrandId, Name, Slug, SKU, Description,
                   Price, StockQuantity, WarrantyMonths, IsActive, CreatedAt, RowVersion
            FROM dbo.Products
            WHERE ProductId IN @ProductIds;
            """;

        var products = await connection.QueryAsync<Product>(
            new CommandDefinition(sql, new { ProductIds = distinctIds }, cancellationToken: cancellationToken));

        return products.ToDictionary(p => p.ProductId);
    }

    public async Task<Product?> GetPublicByIdAsync(long productId, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = $"""
            SELECT p.ProductId, p.CategoryId, p.BrandId, p.Name, p.Slug, p.SKU, p.Description,
                   p.Price, p.StockQuantity, p.WarrantyMonths, p.IsActive, p.CreatedAt, p.RowVersion
            {CatalogBaseFrom}
            WHERE p.ProductId = @ProductId
              AND {PublicVisibilityCondition};
            """;

        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<Product?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = $"""
            SELECT p.ProductId, p.CategoryId, p.BrandId, p.Name, p.Slug, p.SKU, p.Description,
                   p.Price, p.StockQuantity, p.WarrantyMonths, p.IsActive, p.CreatedAt, p.RowVersion
            {CatalogBaseFrom}
            WHERE p.Slug = @Slug
              AND {PublicVisibilityCondition};
            """;

        return await connection.QuerySingleOrDefaultAsync<Product>(
            new CommandDefinition(sql, new { Slug = slug }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<Product>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ProductId, CategoryId, BrandId, Name, Slug, SKU, Description,
                   Price, StockQuantity, WarrantyMonths, IsActive, CreatedAt, RowVersion
            FROM dbo.Products
            ORDER BY CreatedAt DESC;
            """;

        return await connection.QueryAsync<Product>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<Product> Items, int TotalCount)> GetPagedAllAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");

        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.Products;

            SELECT ProductId, CategoryId, BrandId, Name, Slug, SKU, Description,
                   Price, StockQuantity, WarrantyMonths, IsActive, CreatedAt, RowVersion
            FROM dbo.Products
            ORDER BY CreatedAt DESC, ProductId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new { Offset = offset, PageSize = pageSize }, cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<Product>()).ToList();
        return (items, totalCount);
    }

    public async Task<IEnumerable<Product>> GetActiveFilteredAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        CancellationToken cancellationToken = default)
    {
        ValidatePriceRange(minPrice, maxPrice);

        string? normalizedSearch = NormalizeSearchTerm(searchTerm);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = $"""
            SELECT p.ProductId, p.CategoryId, p.BrandId, p.Name, p.Slug, p.SKU, p.Description,
                   p.Price, p.StockQuantity, p.WarrantyMonths, p.IsActive, p.CreatedAt, p.RowVersion
            {CatalogBaseFrom}
            WHERE {PublicVisibilityCondition}
              AND (@CategoryId IS NULL OR p.CategoryId = @CategoryId)
              AND (@BrandId IS NULL OR p.BrandId = @BrandId)
              AND (
                    @SearchTerm IS NULL
                    OR p.Name LIKE @SearchPattern ESCAPE '\'
                    OR p.SKU = @SearchTerm
                  )
              AND (@MinPrice IS NULL OR p.Price >= @MinPrice)
              AND (@MaxPrice IS NULL OR p.Price <= @MaxPrice)
            ORDER BY p.CreatedAt DESC, p.ProductId DESC;
            """;

        return await connection.QueryAsync<Product>(
            new CommandDefinition(
                sql,
                new
                {
                    CategoryId = categoryId,
                    BrandId = brandId,
                    SearchTerm = normalizedSearch,
                    SearchPattern = normalizedSearch is null ? null : $"%{EscapeLikePattern(normalizedSearch)}%",
                    MinPrice = minPrice,
                    MaxPrice = maxPrice
                },
                cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<ProductCatalogItem> Items, int TotalCount)> GetCatalogAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? inStock = null,
        ProductSortOption sortBy = ProductSortOption.Newest,
        int pageNumber = 1,
        int pageSize = 12,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");

        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        ValidatePriceRange(minPrice, maxPrice);

        string orderByClause = GetOrderByClause(sortBy);
        string? normalizedSearch = NormalizeSearchTerm(searchTerm);
        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        string sql = $"""
            SELECT COUNT(*)
            {CatalogBaseFrom}
            {CatalogFilterWhere};

            SELECT
                p.ProductId,
                p.CategoryId,
                c.Name AS CategoryName,
                p.BrandId,
                b.Name AS BrandName,
                p.Name,
                p.Slug,
                p.Price,
                p.StockQuantity,
                p.CreatedAt,
                pi.ImageUrl,
                COALESCE(rev.AverageRating, 0.0) AS AverageRating,
                COALESCE(rev.ReviewCount, 0) AS TotalReviews
            {CatalogBaseFrom}
            OUTER APPLY (
                SELECT TOP 1 img.ImageUrl
                FROM dbo.ProductImages img
                WHERE img.ProductId = p.ProductId
                  AND img.IsPrimary = 1
                ORDER BY img.DisplayOrder ASC, img.ProductImageId ASC
            ) pi
            OUTER APPLY (
                SELECT
                    AVG(CAST(pr.Rating AS FLOAT)) AS AverageRating,
                    COUNT(*) AS ReviewCount
                FROM dbo.ProductReviews pr
                WHERE pr.ProductId = p.ProductId
            ) rev
            {CatalogFilterWhere}
            {orderByClause}
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(
                sql,
                new
                {
                    CategoryId = categoryId,
                    BrandId = brandId,
                    SearchTerm = normalizedSearch,
                    SearchPattern = normalizedSearch is null ? null : $"%{EscapeLikePattern(normalizedSearch)}%",
                    MinPrice = minPrice,
                    MaxPrice = maxPrice,
                    InStock = inStock,
                    Offset = offset,
                    PageSize = pageSize
                },
                cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ProductCatalogItem>()).AsList();

        return (items, totalCount);
    }

    public async Task<bool> ExistsBySlugAsync(
        string slug,
        long? excludeProductId = null,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT CASE WHEN EXISTS (
                SELECT 1
                FROM dbo.Products
                WHERE Slug = @Slug
                  AND (@ExcludeId IS NULL OR ProductId <> @ExcludeId)
            ) THEN 1 ELSE 0 END;
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                sql,
                new { Slug = slug.Trim(), ExcludeId = excludeProductId },
                cancellationToken: cancellationToken));
    }

    public async Task<long> CreateAsync(Product product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);

        if (product.StockQuantity < 0)
            throw new ArgumentOutOfRangeException(nameof(product.StockQuantity), "Stock quantity cannot be negative.");

        using var connection = _connectionFactory.CreateConnection();

        try
        {
            return await DbTransactionHelper.ExecuteAsync(
                connection,
                async (conn, transaction, ct) =>
                {
                    const string getNextSkuSql = """
                        SELECT NEXT VALUE FOR dbo.ProductSkuSequence;
                        """;

                    long skuNumber = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(getNextSkuSql, transaction: transaction, cancellationToken: ct));

                    product.SKU = $"PRD-{skuNumber:D6}";

                    const string insertProductSql = """
                        INSERT INTO dbo.Products (
                            CategoryId,
                            BrandId,
                            Name,
                            Slug,
                            SKU,
                            Description,
                            Price,
                            StockQuantity,
                            WarrantyMonths,
                            IsActive
                        )
                        VALUES (
                            @CategoryId,
                            @BrandId,
                            @Name,
                            @Slug,
                            @SKU,
                            @Description,
                            @Price,
                            @StockQuantity,
                            @WarrantyMonths,
                            @IsActive
                        );

                        SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
                        """;

                    long productId = await conn.ExecuteScalarAsync<long>(
                        new CommandDefinition(insertProductSql, product, transaction: transaction, cancellationToken: ct));

                    if (product.StockQuantity > 0)
                    {
                        const string insertInventorySql = """
                            INSERT INTO dbo.InventoryTransactions (
                                ProductId,
                                QuantityChange,
                                TransactionType,
                                ReferenceOrderId,
                                Notes
                            )
                            VALUES (
                                @ProductId,
                                @QuantityChange,
                                'Restock',
                                NULL,
                                @Notes
                            );
                            """;

                        await conn.ExecuteAsync(
                            new CommandDefinition(
                                insertInventorySql,
                                new
                                {
                                    ProductId = productId,
                                    QuantityChange = product.StockQuantity,
                                    Notes = "Opening stock when creating the product"
                                },
                                transaction: transaction,
                                cancellationToken: ct));
                    }

                    return productId;
                },
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A product with the same slug or SKU already exists.");
        }
    }

    public async Task<bool> UpdateWithRowVersionAsync(Product product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);

        if (product.RowVersion is null || product.RowVersion.Length != 8)
            throw new ArgumentException("A valid RowVersion is required.", nameof(product));

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Products
            SET CategoryId = @CategoryId,
                BrandId = @BrandId,
                Name = @Name,
                Slug = @Slug,
                Description = @Description,
                Price = @Price,
                WarrantyMonths = @WarrantyMonths,
                IsActive = @IsActive
            WHERE ProductId = @ProductId
              AND RowVersion = @RowVersion;
            """;

        try
        {
            int rowsAffected = await connection.ExecuteAsync(
                new CommandDefinition(sql, product, cancellationToken: cancellationToken));

            return rowsAffected > 0;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A product with the same slug or SKU already exists.");
        }
    }

    public async Task<bool> AdjustStockWithTransactionAsync(
        long productId,
        int quantityChange,
        string transactionType,
        string? notes,
        byte[] rowVersion,
        CancellationToken cancellationToken = default)
    {
        if (quantityChange == 0)
            throw new ArgumentException("Quantity change cannot be zero.", nameof(quantityChange));

        if (rowVersion is null || rowVersion.Length != 8)
            throw new ArgumentException("A valid RowVersion is required.", nameof(rowVersion));

        if (!AllowedTransactionTypes.Contains(transactionType))
            throw new ArgumentException("Invalid inventory transaction type.", nameof(transactionType));

        if (transactionType == "Restock" && quantityChange < 0)
            throw new ArgumentException("Restock transactions must increase stock.", nameof(quantityChange));

        if (transactionType == "Sale" && quantityChange > 0)
            throw new ArgumentException("Sale transactions must decrease stock.", nameof(quantityChange));

        if (transactionType == "Return" && quantityChange < 0)
            throw new ArgumentException("Return transactions must increase stock.", nameof(quantityChange));

        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        if (notes?.Length > 500)
            throw new ArgumentException("Notes cannot exceed 500 characters.", nameof(notes));

        using var connection = _connectionFactory.CreateConnection();

        try
        {
            return await DbTransactionHelper.ExecuteAsync(
                connection,
                async (conn, transaction, ct) =>
                {
                    const string updateStockSql = """
                        UPDATE dbo.Products
                        SET StockQuantity = StockQuantity + @QuantityChange
                        WHERE ProductId = @ProductId
                          AND RowVersion = @RowVersion
                          AND (StockQuantity + @QuantityChange) >= 0;
                        """;

                    int updatedRows = await conn.ExecuteAsync(
                        new CommandDefinition(
                            updateStockSql,
                            new
                            {
                                ProductId = productId,
                                QuantityChange = quantityChange,
                                RowVersion = rowVersion
                            },
                            transaction: transaction,
                            cancellationToken: ct));

                    if (updatedRows == 0)
                        return false;

                    const string insertInventoryTxSql = """
                        INSERT INTO dbo.InventoryTransactions (
                            ProductId,
                            QuantityChange,
                            TransactionType,
                            ReferenceOrderId,
                            Notes
                        )
                        VALUES (
                            @ProductId,
                            @QuantityChange,
                            @TransactionType,
                            NULL,
                            @Notes
                        );
                        """;

                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            insertInventoryTxSql,
                            new
                            {
                                ProductId = productId,
                                QuantityChange = quantityChange,
                                TransactionType = transactionType,
                                Notes = notes
                            },
                            transaction: transaction,
                            cancellationToken: ct));

                    return true;
                },
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("A product with the same slug or SKU already exists.");
        }
    }

    public async Task<bool> SetActiveStatusAsync(
        long productId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.Products
            SET IsActive = @IsActive
            WHERE ProductId = @ProductId;
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { ProductId = productId, IsActive = isActive },
                cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    private const string ProductDetailsSelectFrom = $"""
        SELECT
            p.ProductId,
            p.BrandId,
            p.CategoryId,
            p.Name,
            p.Slug,
            p.SKU,
            p.Description,
            p.Price,
            p.StockQuantity,
            p.WarrantyMonths,
            p.IsActive,
            p.CreatedAt,
            p.RowVersion,

            c.Name AS CategoryName,
            b.Name AS BrandName,
            pi.ImageUrl,
            COALESCE(rev.AverageRating, 0.0) AS AverageRating,
            COALESCE(rev.ReviewCount, 0) AS TotalReviews

        {CatalogBaseFrom}

        OUTER APPLY (
            SELECT TOP 1 img.ImageUrl
            FROM dbo.ProductImages img
            WHERE img.ProductId = p.ProductId
              AND img.IsPrimary = 1
            ORDER BY img.DisplayOrder ASC, img.ProductImageId ASC
        ) pi

        OUTER APPLY (
            SELECT
                AVG(CAST(pr.Rating AS FLOAT)) AS AverageRating,
                COUNT(*) AS ReviewCount
            FROM dbo.ProductReviews pr
            WHERE pr.ProductId = p.ProductId
        ) rev
        """;

    public async Task<ProductDetails?> GetDetailsByIdAsync(
        long productId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = $"""
            {ProductDetailsSelectFrom}
            WHERE p.ProductId = @ProductId
              AND (@IncludeInactive = 1 OR ({PublicVisibilityCondition}));
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductDetails>(
            new CommandDefinition(
                sql,
                new { ProductId = productId, IncludeInactive = includeInactive },
                cancellationToken: cancellationToken));
    }

    public async Task<ProductDetails?> GetPublicDetailsBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = $"""
            {ProductDetailsSelectFrom}
            WHERE p.Slug = @Slug
              AND {PublicVisibilityCondition};
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductDetails>(
            new CommandDefinition(sql, new { Slug = slug }, cancellationToken: cancellationToken));
    }

    private static void ValidatePriceRange(decimal? minPrice, decimal? maxPrice)
    {
        if (minPrice < 0 || maxPrice < 0)
            throw new ArgumentOutOfRangeException(nameof(minPrice), "Price filters cannot be negative.");

        if (minPrice.HasValue && maxPrice.HasValue && minPrice > maxPrice)
            throw new ArgumentException("Minimum price cannot exceed maximum price.");
    }

    private static string? NormalizeSearchTerm(string? searchTerm) =>
        string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim();

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);

    private static string GetOrderByClause(ProductSortOption sortBy) => sortBy switch
    {
        ProductSortOption.Newest => "ORDER BY p.CreatedAt DESC, p.ProductId DESC",
        ProductSortOption.PriceAsc => "ORDER BY p.Price ASC, p.ProductId ASC",
        ProductSortOption.PriceDesc => "ORDER BY p.Price DESC, p.ProductId DESC",
        ProductSortOption.NameAsc => "ORDER BY p.Name ASC, p.ProductId ASC",
        ProductSortOption.NameDesc => "ORDER BY p.Name DESC, p.ProductId DESC",
        _ => throw new ArgumentOutOfRangeException(nameof(sortBy), "Unsupported sort option.")
    };
}
