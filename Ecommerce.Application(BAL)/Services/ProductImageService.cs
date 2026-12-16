using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Helpers;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class ProductImageService : IProductImageService
{
    private readonly IProductImageRepository _productImageRepository;
    private readonly IProductRepository _productRepository;

    public ProductImageService(
        IProductImageRepository productImageRepository,
        IProductRepository productRepository)
    {
        _productImageRepository = productImageRepository;
        _productRepository = productRepository;
    }

    public async Task<ProductImageDto?> GetByIdAsync(
        long imageId,
        CancellationToken cancellationToken = default)
    {
        if (imageId <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageId));

        var image = await _productImageRepository.GetByIdAsync(imageId, cancellationToken);

        return image is null ? null : MapToDto(image);
    }

    public async Task<IEnumerable<ProductImageDto>> GetByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        await EnsureProductExistsAsync(productId, cancellationToken);

        var images = await _productImageRepository.GetByProductIdAsync(productId, cancellationToken);

        return images.Select(MapToDto);
    }

    public async Task<ProductImageDto?> GetMainImageByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        await EnsureProductExistsAsync(productId, cancellationToken);

        var image = await _productImageRepository.GetMainImageByProductIdAsync(productId, cancellationToken);

        return image is null ? null : MapToDto(image);
    }

    public async Task<ProductImageDto> CreateAsync(
        long productId,
        CreateProductImageDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        await EnsureProductExistsAsync(productId, cancellationToken);

        string imageUrl = UrlValidationHelper.ValidateAbsoluteHttpUrl(dto.ImageUrl, "Image URL");
        string? altText = NormalizeAltText(dto.AltText);
        ValidateDisplayOrder(dto.DisplayOrder);

        var currentMainImage = await _productImageRepository.GetMainImageByProductIdAsync(
            productId,
            cancellationToken);

        bool isPrimary = dto.IsPrimary || currentMainImage is null;

        var image = new ProductImage
        {
            ProductId = productId,
            ImageUrl = imageUrl,
            AltText = altText,
            DisplayOrder = dto.DisplayOrder,
            IsPrimary = isPrimary
        };

        long imageId = await _productImageRepository.CreateAsync(image, cancellationToken);

        var createdImage = await _productImageRepository.GetByIdAsync(imageId, cancellationToken);

        if (createdImage is null)
            throw new InvalidOperationException("The product image was created but could not be retrieved.");

        return MapToDto(createdImage);
    }

    public async Task<bool> UpdateAsync(
        long productId,
        long imageId,
        UpdateProductImageDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (imageId <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageId));

        await EnsureProductExistsAsync(productId, cancellationToken);

        var existingImage = await _productImageRepository.GetByIdAsync(imageId, cancellationToken);

        if (existingImage is null || existingImage.ProductId != productId)
            return false;

        existingImage.ImageUrl = UrlValidationHelper.ValidateAbsoluteHttpUrl(dto.ImageUrl, "Image URL");
        existingImage.AltText = NormalizeAltText(dto.AltText);
        ValidateDisplayOrder(dto.DisplayOrder);
        existingImage.DisplayOrder = dto.DisplayOrder;

        return await _productImageRepository.UpdateAsync(existingImage, cancellationToken);
    }

    public async Task<bool> SetMainImageAsync(
        long productId,
        long imageId,
        CancellationToken cancellationToken = default)
    {
        if (imageId <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageId));

        await EnsureProductExistsAsync(productId, cancellationToken);

        return await _productImageRepository.SetMainImageAsync(imageId, productId, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        long productId,
        long imageId,
        CancellationToken cancellationToken = default)
    {
        if (imageId <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageId));

        await EnsureProductExistsAsync(productId, cancellationToken);

        return await _productImageRepository.DeleteAsync(imageId, productId, cancellationToken);
    }

    private async Task EnsureProductExistsAsync(long productId, CancellationToken cancellationToken)
    {
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId));

        var product = await _productRepository.GetByIdAsync(productId, cancellationToken);

        if (product is null)
            throw new KeyNotFoundException($"Product with ID {productId} was not found.");
    }

    private static string? NormalizeAltText(string? altText)
    {
        if (string.IsNullOrWhiteSpace(altText))
            return null;

        altText = altText.Trim();

        if (altText.Length > 200)
            throw new ArgumentException("Alt text cannot exceed 200 characters.");

        return altText;
    }

    private static void ValidateDisplayOrder(int displayOrder)
    {
        if (displayOrder < 0)
            throw new ArgumentOutOfRangeException(nameof(displayOrder), "Display order cannot be negative.");
    }

    private static ProductImageDto MapToDto(ProductImage image)
    {
        return new ProductImageDto
        {
            ProductImageId = image.ProductImageId,
            ProductId = image.ProductId,
            ImageUrl = image.ImageUrl,
            AltText = image.AltText,
            IsPrimary = image.IsPrimary,
            DisplayOrder = image.DisplayOrder
        };
    }
}
