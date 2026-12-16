using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Core.Entities;

namespace Ecommerce.Core.Interfaces;

public interface IProductReviewRepository
{
    Task<ProductReview?> GetByIdAsync(long reviewId, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductReview>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ProductReview> Items, int TotalCount)> GetPagedByProductIdAsync(
        long productId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductReview>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ProductReview> Items, int TotalCount)> GetPagedByUserIdAsync(
        long userId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<ProductReview?> GetByProductAndUserAsync(long productId, long userId, CancellationToken cancellationToken = default);

    Task<(double AverageRating, int TotalReviews)> GetRatingSummaryAsync(long productId, CancellationToken cancellationToken = default);

    Task<long> CreateAsync(ProductReview review, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(ProductReview review, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long reviewId, long userId, bool isAdmin = false, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductReviewDetails>> GetDetailsByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<ProductReviewDetails> Items, int TotalCount)> GetPagedDetailsByProductIdAsync(
        long productId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);
}
