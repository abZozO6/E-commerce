using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class ProductSpecificationService : IProductSpecificationService
{
    private readonly IProductSpecificationRepository _specificationRepository;
    private readonly IProductRepository _productRepository;

    public ProductSpecificationService(
        IProductSpecificationRepository specificationRepository,
        IProductRepository productRepository)
    {
        _specificationRepository = specificationRepository;
        _productRepository = productRepository;
    }

    public async Task<ProductSpecificationDto?> GetByIdAsync(
        long specId,
        CancellationToken cancellationToken = default)
    {
        if (specId <= 0)
            throw new ArgumentOutOfRangeException(nameof(specId));

        var specification = await _specificationRepository.GetByIdAsync(specId, cancellationToken);

        return specification is null ? null : MapToDto(specification);
    }

    public async Task<IEnumerable<ProductSpecificationDto>> GetByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        await EnsureProductExistsAsync(productId, cancellationToken);

        var specifications = await _specificationRepository.GetByProductIdAsync(productId, cancellationToken);

        return specifications.Select(MapToDto);
    }

    public async Task<ProductSpecificationDto> UpsertAsync(
        long productId,
        UpsertProductSpecificationDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        await EnsureProductExistsAsync(productId, cancellationToken);

        var specification = MapToEntity(productId, dto);

        long specId = await _specificationRepository.UpsertAsync(specification, cancellationToken);

        var savedSpecification = await _specificationRepository.GetByIdAsync(specId, cancellationToken);

        if (savedSpecification is null)
            throw new InvalidOperationException("The specification was saved but could not be retrieved.");

        return MapToDto(savedSpecification);
    }

    public async Task<bool> ReplaceProductSpecificationsAsync(
        long productId,
        IEnumerable<UpsertProductSpecificationDto> specifications,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specifications);

        await EnsureProductExistsAsync(productId, cancellationToken);

        var specificationList = specifications
            .Select(dto =>
            {
                ArgumentNullException.ThrowIfNull(dto);
                return MapToEntity(productId, dto);
            })
            .ToList();

        return await _specificationRepository.ReplaceProductSpecificationsAsync(
            productId,
            specificationList,
            cancellationToken);
    }

    public async Task<bool> UpdateAsync(
        long productId,
        long specId,
        UpsertProductSpecificationDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (specId <= 0)
            throw new ArgumentOutOfRangeException(nameof(specId));

        await EnsureProductExistsAsync(productId, cancellationToken);

        var specification = MapToEntity(productId, dto);
        specification.SpecificationId = specId;

        var existingSpecs = await _specificationRepository.GetByProductIdAsync(productId, cancellationToken);

        if (!existingSpecs.Any(s => s.SpecificationId == specId))
            return false;

        bool duplicateSpecName = existingSpecs.Any(s =>
            s.SpecificationId != specId &&
            string.Equals(s.SpecName, specification.SpecName, StringComparison.OrdinalIgnoreCase));

        if (duplicateSpecName)
        {
            throw new InvalidOperationException(
                $"A specification named '{specification.SpecName}' already exists for this product.");
        }

        return await _specificationRepository.UpdateAsync(specification, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        long productId,
        long specId,
        CancellationToken cancellationToken = default)
    {
        if (specId <= 0)
            throw new ArgumentOutOfRangeException(nameof(specId));

        await EnsureProductExistsAsync(productId, cancellationToken);

        return await _specificationRepository.DeleteAsync(specId, productId, cancellationToken);
    }

    private async Task EnsureProductExistsAsync(long productId, CancellationToken cancellationToken)
    {
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId));

        var product = await _productRepository.GetByIdAsync(productId, cancellationToken);

        if (product is null)
            throw new KeyNotFoundException($"Product with ID {productId} was not found.");
    }

    private static ProductSpecification MapToEntity(
        long productId,
        UpsertProductSpecificationDto dto)
    {
        string name = dto.SpecName?.Trim() ?? string.Empty;
        string value = dto.SpecValue?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Specification name is required.");

        if (name.Length > 100)
            throw new ArgumentException("Specification name cannot exceed 100 characters.");

        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Specification value is required.");

        if (value.Length > 500)
            throw new ArgumentException("Specification value cannot exceed 500 characters.");

        if (dto.DisplayOrder < 0)
            throw new ArgumentOutOfRangeException(nameof(dto.DisplayOrder), "Display order cannot be negative.");

        return new ProductSpecification
        {
            ProductId = productId,
            SpecName = name,
            SpecValue = value,
            DisplayOrder = dto.DisplayOrder
        };
    }

    private static ProductSpecificationDto MapToDto(ProductSpecification specification)
    {
        return new ProductSpecificationDto
        {
            SpecId = specification.SpecificationId,
            ProductId = specification.ProductId,
            SpecName = specification.SpecName,
            SpecValue = specification.SpecValue,
            DisplayOrder = specification.DisplayOrder
        };
    }
}
