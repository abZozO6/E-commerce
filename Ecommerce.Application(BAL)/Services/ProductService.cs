using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Enums;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class ProductService : IProductService
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 12;
    public const int MaxPageSize = 100;
    public const int MaxSearchTermLength = 200;

    private readonly IProductRepository _productRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IBrandRepository _brandRepository;

    public ProductService(
        IProductRepository productRepository,
        ICategoryRepository categoryRepository,
        IBrandRepository brandRepository)
    {
        _productRepository = productRepository;
        _categoryRepository = categoryRepository;
        _brandRepository = brandRepository;
    }

    public async Task<PublicProductDetailsDto?> GetByIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        var product = await _productRepository.GetDetailsByIdAsync(
            productId,
            includeInactive: false,
            cancellationToken: cancellationToken);

        return product is null ? null : MapToPublicDetailsDto(product);
    }

    public async Task<ProductDto?> GetByIdForAdminAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        var product = await _productRepository.GetByIdAsync(productId, cancellationToken);

        return product is null ? null : MapToDto(product);
    }

    public async Task<PublicProductDetailsDto?> GetBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
            throw new ArgumentException("Slug is required.");

        var product = await _productRepository.GetPublicDetailsBySlugAsync(slug.Trim(), cancellationToken);

        return product is null ? null : MapToPublicDetailsDto(product);
    }

    public async Task<IEnumerable<ProductDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var products = await _productRepository.GetAllAsync(cancellationToken);

        return products.Select(MapToDto);
    }

    public async Task<PagedResult<ProductDto>> GetAllPagedAsync(
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationHelper.Validate(pageNumber, pageSize);

        var (items, totalCount) = await _productRepository.GetPagedAllAsync(pageNumber, pageSize, cancellationToken);
        return PaginationHelper.ToPagedResult(items.Select(MapToDto).ToList(), totalCount, pageNumber, pageSize);
    }

    public async Task<IEnumerable<ProductDto>> GetActiveFilteredAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedSearch = ValidateAndNormalizeCatalogFilters(
            categoryId,
            brandId,
            searchTerm,
            minPrice,
            maxPrice);

        var products = await _productRepository.GetActiveFilteredAsync(
            categoryId,
            brandId,
            normalizedSearch,
            minPrice,
            maxPrice,
            cancellationToken);

        return products.Select(MapToDto);
    }

    public async Task<PagedResult<ProductCardDto>> GetCatalogAsync(
        long? categoryId = null,
        long? brandId = null,
        string? searchTerm = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        bool? inStock = null,
        string? sortBy = null,
        int pageNumber = DefaultPageNumber,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentException("Page number must be at least 1.");

        if (pageSize < 1 || pageSize > MaxPageSize)
            throw new ArgumentException($"Page size must be between 1 and {MaxPageSize}.");

        string? normalizedSearch = ValidateAndNormalizeCatalogFilters(
            categoryId,
            brandId,
            searchTerm,
            minPrice,
            maxPrice);

        var sortOption = ParseSortOption(sortBy);

        var (items, totalCount) = await _productRepository.GetCatalogAsync(
            categoryId,
            brandId,
            normalizedSearch,
            minPrice,
            maxPrice,
            inStock,
            sortOption,
            pageNumber,
            pageSize,
            cancellationToken);

        int totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)pageSize);

        return new PagedResult<ProductCardDto>
        {
            Items = items.Select(MapToCardDto).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = totalPages
        };
    }

    public async Task<ProductDto> CreateAsync(CreateProductDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        string name = ValidateAndNormalizeName(dto.Name);
        string slug = SlugGenerator.Generate(name);

        if (slug.Length > 220)
            throw new ArgumentException("Product slug cannot exceed 220 characters.");

        ValidatePricingAndWarranty(dto.Price, dto.WarrantyMonths, dto.InitialStockQuantity);

        await ValidateCategoryAndBrandAsync(dto.CategoryId, dto.BrandId, cancellationToken);

        bool slugExists = await _productRepository.ExistsBySlugAsync(slug, cancellationToken: cancellationToken);

        if (slugExists)
            throw new InvalidOperationException("A product with the same slug already exists.");

        var product = new Product
        {
            CategoryId = dto.CategoryId,
            BrandId = dto.BrandId,
            Name = name,
            Slug = slug,
            Description = NormalizeDescription(dto.Description),
            Price = dto.Price,
            StockQuantity = dto.InitialStockQuantity,
            WarrantyMonths = dto.WarrantyMonths,
            IsActive = true
        };

        long productId = await _productRepository.CreateAsync(product, cancellationToken);

        var createdProduct = await _productRepository.GetByIdAsync(productId, cancellationToken);

        if (createdProduct is null)
            throw new InvalidOperationException("Product was created but could not be retrieved.");

        return MapToDto(createdProduct);
    }

    public async Task<bool> UpdateAsync(
        long productId,
        UpdateProductDto dto,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        ArgumentNullException.ThrowIfNull(dto);

        byte[] rowVersionBytes = DecodeRowVersion(dto.RowVersion);
        string name = ValidateAndNormalizeName(dto.Name);

        ValidatePricingAndWarranty(dto.Price, dto.WarrantyMonths, stockQuantity: 0);

        var existingProduct = await _productRepository.GetByIdAsync(productId, cancellationToken);

        if (existingProduct is null)
            return false;

        await ValidateCategoryAndBrandAsync(dto.CategoryId, dto.BrandId, cancellationToken);

        existingProduct.CategoryId = dto.CategoryId;
        existingProduct.BrandId = dto.BrandId;
        existingProduct.Name = name;
        existingProduct.Description = NormalizeDescription(dto.Description);
        existingProduct.Price = dto.Price;
        existingProduct.WarrantyMonths = dto.WarrantyMonths;
        existingProduct.IsActive = dto.IsActive;
        existingProduct.RowVersion = rowVersionBytes;

        bool updated = await _productRepository.UpdateWithRowVersionAsync(existingProduct, cancellationToken);

        if (!updated)
            throw new InvalidOperationException("The product was modified by another user. Please refresh and try again.");

        return true;
    }

    public async Task<bool> AdjustStockAsync(
        long productId,
        AdjustStockDto dto,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        ArgumentNullException.ThrowIfNull(dto);

        if (dto.QuantityChange == 0)
            throw new ArgumentException("Quantity change cannot be zero.");

        if (dto.TransactionType != "Restock" && dto.TransactionType != "Adjustment")
            throw new ArgumentException("TransactionType must be 'Restock' or 'Adjustment'.");

        if (dto.TransactionType == "Restock" && dto.QuantityChange < 0)
            throw new ArgumentException("Restock transactions must increase stock.");

        byte[] rowVersionBytes = DecodeRowVersion(dto.RowVersion);
        string? notes = NormalizeDescription(dto.Notes);

        if (notes?.Length > 500)
            throw new ArgumentException("Notes cannot exceed 500 characters.");

        var existingProduct = await _productRepository.GetByIdAsync(productId, cancellationToken);

        if (existingProduct is null)
            return false;

        long resultingStock = (long)existingProduct.StockQuantity + dto.QuantityChange;

        if (resultingStock < 0)
            throw new InvalidOperationException("Insufficient stock for this adjustment.");

        if (resultingStock > int.MaxValue)
            throw new InvalidOperationException("Stock quantity exceeds the maximum allowed value.");

        bool adjusted = await _productRepository.AdjustStockWithTransactionAsync(
            productId,
            dto.QuantityChange,
            dto.TransactionType,
            notes,
            rowVersionBytes,
            cancellationToken);

        if (!adjusted)
            throw new InvalidOperationException("Stock adjustment failed due to concurrent modification or insufficient stock. Please refresh.");

        return true;
    }

    public async Task<bool> SetActiveStatusAsync(
        long productId,
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        return await _productRepository.SetActiveStatusAsync(productId, isActive, cancellationToken);
    }

    private async Task ValidateCategoryAndBrandAsync(
        long categoryId,
        long? brandId,
        CancellationToken cancellationToken)
    {
        if (categoryId <= 0)
            throw new ArgumentException("Invalid category ID.");

        var category = await _categoryRepository.GetByIdAsync(categoryId, cancellationToken);

        if (category is null)
            throw new KeyNotFoundException("Category was not found.");

        if (!category.IsActive)
            throw new InvalidOperationException("Cannot assign a product to an inactive category.");

        if (brandId.HasValue)
        {
            if (brandId.Value <= 0)
                throw new ArgumentException("Invalid brand ID.");

            var brand = await _brandRepository.GetByIdAsync(brandId.Value, cancellationToken);

            if (brand is null)
                throw new KeyNotFoundException("Brand was not found.");

            if (!brand.IsActive)
                throw new InvalidOperationException("Cannot assign a product to an inactive brand.");
        }
    }

    public async Task<PublicProductDetailsDto?> GetDetailsByIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        var product = await _productRepository.GetDetailsByIdAsync(
            productId,
            includeInactive: false,
            cancellationToken: cancellationToken);

        return product is null ? null : MapToPublicDetailsDto(product);
    }

    public async Task<ProductDetailsDto?> GetDetailsByIdForAdminAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        if (productId <= 0)
            throw new ArgumentException("Invalid product ID.");

        var product = await _productRepository.GetDetailsByIdAsync(
            productId,
            includeInactive: true,
            cancellationToken: cancellationToken);

        return product is null ? null : MapToDetailsDto(product);
    }

    private static string ValidateAndNormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Product name is required.");

        name = name.Trim();

        if (name.Length > 200)
            throw new ArgumentException("Product name cannot exceed 200 characters.");

        return name;
    }

    private static void ValidatePricingAndWarranty(decimal price, int? warrantyMonths, int stockQuantity)
    {
        if (price < 0)
            throw new ArgumentException("Product price cannot be negative.");

        if (warrantyMonths.HasValue && warrantyMonths.Value < 0)
            throw new ArgumentException("Warranty months cannot be negative.");

        if (stockQuantity < 0)
            throw new ArgumentException("Stock quantity cannot be negative.");
    }

    private static string? NormalizeDescription(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[] DecodeRowVersion(string rowVersionBase64)
    {
        if (string.IsNullOrWhiteSpace(rowVersionBase64))
            throw new ArgumentException("RowVersion is required for concurrency check.");

        try
        {
            byte[] bytes = Convert.FromBase64String(rowVersionBase64.Trim());

            if (bytes.Length != 8)
                throw new ArgumentException("Invalid RowVersion length.");

            return bytes;
        }
        catch (FormatException)
        {
            throw new ArgumentException("Invalid RowVersion format. Expected a valid Base64 string.");
        }
    }

    private static string? ValidateAndNormalizeCatalogFilters(
        long? categoryId,
        long? brandId,
        string? searchTerm,
        decimal? minPrice,
        decimal? maxPrice)
    {
        if (categoryId.HasValue && categoryId.Value <= 0)
            throw new ArgumentException("Invalid category ID.");

        if (brandId.HasValue && brandId.Value <= 0)
            throw new ArgumentException("Invalid brand ID.");

        if (minPrice.HasValue && minPrice.Value < 0)
            throw new ArgumentException("Minimum price cannot be negative.");

        if (maxPrice.HasValue && maxPrice.Value < 0)
            throw new ArgumentException("Maximum price cannot be negative.");

        if (minPrice.HasValue && maxPrice.HasValue && minPrice.Value > maxPrice.Value)
            throw new ArgumentException("Minimum price cannot be greater than maximum price.");

        string? normalizedSearch = string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm.Trim();

        if (normalizedSearch?.Length > MaxSearchTermLength)
            throw new ArgumentException($"Search term cannot exceed {MaxSearchTermLength} characters.");

        return normalizedSearch;
    }

    private static ProductSortOption ParseSortOption(string? sortBy)
    {
        if (string.IsNullOrWhiteSpace(sortBy))
            return ProductSortOption.Newest;

        return sortBy.Trim().ToLowerInvariant() switch
        {
            "newest" => ProductSortOption.Newest,
            "price_asc" => ProductSortOption.PriceAsc,
            "price_desc" => ProductSortOption.PriceDesc,
            "name_asc" => ProductSortOption.NameAsc,
            "name_desc" => ProductSortOption.NameDesc,
            _ => throw new ArgumentException(
                "Invalid sortBy value. Allowed values are: newest, price_asc, price_desc, name_asc, name_desc.")
        };
    }

    private static ProductCardDto MapToCardDto(ProductCatalogItem item)
    {
        return new ProductCardDto
        {
            ProductId = item.ProductId,
            CategoryId = item.CategoryId,
            CategoryName = item.CategoryName,
            BrandId = item.BrandId,
            BrandName = item.BrandName,
            Name = item.Name,
            Slug = item.Slug,
            Price = item.Price,
            InStock = item.StockQuantity > 0,
            ImageUrl = item.ImageUrl,
            AverageRating = Math.Round(item.AverageRating, 2, MidpointRounding.AwayFromZero),
            TotalReviews = item.TotalReviews,
            CreatedAt = item.CreatedAt
        };
    }

    private static PublicProductDetailsDto MapToPublicDetailsDto(ProductDetails product)
    {
        return new PublicProductDetailsDto
        {
            ProductId = product.ProductId,
            CategoryId = product.CategoryId,
            CategoryName = product.CategoryName,
            BrandId = product.BrandId,
            BrandName = product.BrandName,
            Name = product.Name,
            Slug = product.Slug,
            SKU = product.SKU,
            Description = product.Description,
            Price = product.Price,
            InStock = product.StockQuantity > 0,
            WarrantyMonths = product.WarrantyMonths,
            ImageUrl = product.ImageUrl,
            AverageRating = Math.Round(product.AverageRating, 2, MidpointRounding.AwayFromZero),
            TotalReviews = product.TotalReviews,
            CreatedAt = product.CreatedAt
        };
    }

    private static ProductDetailsDto MapToDetailsDto(ProductDetails product)
    {
        return new ProductDetailsDto
        {
            ProductId = product.ProductId,
            BrandId = product.BrandId,
            CategoryId = product.CategoryId,
            Name = product.Name,
            Slug = product.Slug,
            SKU = product.SKU,
            Description = product.Description,
            Price = product.Price,
            StockQuantity = product.StockQuantity,
            WarrantyMonths = product.WarrantyMonths,
            IsActive = product.IsActive,
            CreatedAt = product.CreatedAt,
            RowVersion = product.RowVersion is not null ? Convert.ToBase64String(product.RowVersion) : string.Empty,
            CategoryName = product.CategoryName,
            BrandName = product.BrandName,
            ImageUrl = product.ImageUrl
        };
    }

    private static ProductDto MapToDto(Product product)
    {
        return new ProductDto
        {
            ProductId = product.ProductId,
            CategoryId = product.CategoryId,
            BrandId = product.BrandId,
            Name = product.Name,
            Slug = product.Slug,
            Sku = product.SKU,
            Description = product.Description,
            Price = product.Price,
            StockQuantity = product.StockQuantity,
            WarrantyMonths = product.WarrantyMonths,
            IsActive = product.IsActive,
            CreatedAt = product.CreatedAt,
            RowVersion = product.RowVersion is not null ? Convert.ToBase64String(product.RowVersion) : string.Empty
        };
    }
}
