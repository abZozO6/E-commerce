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
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;

namespace Ecommerce.Application_BAL_.Services;

public class ProductReviewService : IProductReviewService
{
    private readonly IProductReviewRepository _reviewRepository;
    private readonly IProductRepository _productRepository;
    private readonly IOrderItemRepository _orderItemRepository;

    public ProductReviewService(
        IProductReviewRepository reviewRepository,
        IProductRepository productRepository,
        IOrderItemRepository orderItemRepository)
    {
        _reviewRepository = reviewRepository
            ?? throw new ArgumentNullException(nameof(reviewRepository));

        _productRepository = productRepository
            ?? throw new ArgumentNullException(nameof(productRepository));

        _orderItemRepository = orderItemRepository
            ?? throw new ArgumentNullException(nameof(orderItemRepository));
    }

    public async Task<ProductReviewDto?> GetByIdAsync(
        long reviewId,
        CancellationToken cancellationToken = default)
    {
        if (reviewId <= 0)
            throw new ArgumentOutOfRangeException(nameof(reviewId));

        var review = await _reviewRepository.GetByIdAsync(reviewId, cancellationToken);

        if (review is null)
            return null;

        var product = await _productRepository.GetPublicByIdAsync(review.ProductId, cancellationToken);
        if (product is null)
            return null;

        return MapToDto(review);
    }

    public async Task<IEnumerable<ProductReviewDto>> GetByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        var reviews = await _reviewRepository.GetByProductIdAsync(productId, cancellationToken);

        return reviews.Select(MapToDto);
    }

    public async Task<PagedResult<ProductReviewDto>> GetPagedByProductIdAsync(
        long productId,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationHelper.Validate(pageNumber, pageSize);
        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        var (items, totalCount) = await _reviewRepository.GetPagedByProductIdAsync(
            productId, pageNumber, pageSize, cancellationToken);
        return PaginationHelper.ToPagedResult(items.Select(MapToDto).ToList(), totalCount, pageNumber, pageSize);
    }

    public async Task<IEnumerable<ProductReviewDto>> GetByUserIdAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        var reviews = await _reviewRepository.GetByUserIdAsync(userId, cancellationToken);

        return reviews.Select(MapToDto);
    }

    public async Task<PagedResult<ProductReviewDto>> GetPagedByUserIdAsync(
        long userId,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        PaginationHelper.Validate(pageNumber, pageSize);

        var (items, totalCount) = await _reviewRepository.GetPagedByUserIdAsync(
            userId, pageNumber, pageSize, cancellationToken);
        return PaginationHelper.ToPagedResult(items.Select(MapToDto).ToList(), totalCount, pageNumber, pageSize);
    }

    public async Task<ProductRatingSummaryDto> GetRatingSummaryAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        var summary = await _reviewRepository.GetRatingSummaryAsync(productId, cancellationToken);

        return new ProductRatingSummaryDto
        {
            ProductId = productId,
            AverageRating = Math.Round(summary.AverageRating, 2),
            TotalReviews = summary.TotalReviews
        };
    }

    public async Task<ProductReviewDto> CreateAsync(
        long productId,
        long userId,
        CreateProductReviewDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        ValidateRating(dto.Rating);

        string? comment = NormalizeComment(dto.Comment);

        bool hasPurchased = await _orderItemRepository.HasUserPurchasedProductAsync(
            userId,
            productId,
            cancellationToken);

        if (!hasPurchased)
            throw new ForbiddenException("You can only review products you have purchased.");

        var existingReview = await _reviewRepository.GetByProductAndUserAsync(
            productId,
            userId,
            cancellationToken);

        if (existingReview is not null)
            throw new InvalidOperationException("You have already reviewed this product.");

        var review = new ProductReview
        {
            ProductId = productId,
            UserId = userId,
            Rating = dto.Rating,
            Comment = comment
        };

        long reviewId = await _reviewRepository.CreateAsync(review, cancellationToken);

        var createdReview = await _reviewRepository.GetByIdAsync(reviewId, cancellationToken);

        if (createdReview is null)
            throw new InvalidOperationException("The review was created but could not be retrieved.");

        return MapToDto(createdReview);
    }

    public async Task<bool> UpdateAsync(
        long productId,
        long reviewId,
        long userId,
        UpdateProductReviewDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (reviewId <= 0)
            throw new ArgumentOutOfRangeException(nameof(reviewId));

        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        ValidateRating(dto.Rating);

        var existingReview = await _reviewRepository.GetByIdAsync(reviewId, cancellationToken);

        if (existingReview is null ||
            existingReview.ProductId != productId ||
            existingReview.UserId != userId)
        {
            return false;
        }

        existingReview.Rating = dto.Rating;
        existingReview.Comment = NormalizeComment(dto.Comment);

        return await _reviewRepository.UpdateAsync(existingReview, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        long productId,
        long reviewId,
        long userId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        if (reviewId <= 0)
            throw new ArgumentOutOfRangeException(nameof(reviewId));

        if (userId <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId));

        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        var existingReview = await _reviewRepository.GetByIdAsync(reviewId, cancellationToken);

        if (existingReview is null || existingReview.ProductId != productId)
            return false;

        if (!isAdmin && existingReview.UserId != userId)
            return false;

        return await _reviewRepository.DeleteAsync(reviewId, userId, isAdmin, cancellationToken);
    }

    public async Task<IEnumerable<ProductReviewDetailsDto>> GetDetailsByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        var reviews = await _reviewRepository.GetDetailsByProductIdAsync(productId, cancellationToken);

        return reviews.Select(MapToDetailsDto);
    }

    public async Task<PagedResult<ProductReviewDetailsDto>> GetPagedDetailsByProductIdAsync(
        long productId,
        int pageNumber = PaginationHelper.DefaultPageNumber,
        int pageSize = PaginationHelper.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        PaginationHelper.Validate(pageNumber, pageSize);
        await EnsurePublicProductExistsAsync(productId, cancellationToken);

        var (items, totalCount) = await _reviewRepository.GetPagedDetailsByProductIdAsync(
            productId, pageNumber, pageSize, cancellationToken);
        return PaginationHelper.ToPagedResult(items.Select(MapToDetailsDto).ToList(), totalCount, pageNumber, pageSize);
    }

    private static ProductReviewDetailsDto MapToDetailsDto(ProductReviewDetails review) => new()
    {
        ReviewId = review.ReviewId,
        ProductId = review.ProductId,
        UserId = review.UserId,
        Rating = review.Rating,
        Comment = review.Comment,
        CreatedAt = review.CreatedAt,
        UserFullName = review.UserFullName
    };

    private async Task EnsurePublicProductExistsAsync(long productId, CancellationToken cancellationToken)
    {
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId));

        var product = await _productRepository.GetPublicByIdAsync(productId, cancellationToken);

        if (product is null)
            throw new KeyNotFoundException($"Product with ID {productId} was not found or is unavailable.");
    }

    private static void ValidateRating(byte rating)
    {
        if (rating is < 1 or > 5)
            throw new ArgumentOutOfRangeException(nameof(rating), "Rating must be between 1 and 5.");
    }

    private static string? NormalizeComment(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            return null;

        comment = comment.Trim();

        if (comment.Length > 1000)
            throw new ArgumentException("Comment cannot exceed 1000 characters.", nameof(comment));

        return comment;
    }

    private static ProductReviewDto MapToDto(ProductReview review)
    {
        return new ProductReviewDto
        {
            ReviewId = review.ReviewId,
            ProductId = review.ProductId,
            UserId = review.UserId,
            Rating = review.Rating,
            Comment = review.Comment,
            CreatedAt = review.CreatedAt
        };
    }
}
