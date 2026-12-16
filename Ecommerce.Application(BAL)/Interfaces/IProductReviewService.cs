using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;

namespace Ecommerce.Application_BAL_.Interfaces;

public interface IProductReviewService
{
    Task<ProductReviewDto?> GetByIdAsync(long reviewId, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductReviewDto>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<PagedResult<ProductReviewDto>> GetPagedByProductIdAsync(
        long productId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductReviewDto>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<PagedResult<ProductReviewDto>> GetPagedByUserIdAsync(
        long userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<ProductRatingSummaryDto> GetRatingSummaryAsync(long productId, CancellationToken cancellationToken = default);

    Task<ProductReviewDto> CreateAsync(long productId, long userId, CreateProductReviewDto dto, CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(long productId, long reviewId, long userId, UpdateProductReviewDto dto, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long productId, long reviewId, long userId, bool isAdmin = false, CancellationToken cancellationToken = default);

    Task<IEnumerable<ProductReviewDetailsDto>> GetDetailsByProductIdAsync(long productId, CancellationToken cancellationToken = default);

    Task<PagedResult<ProductReviewDetailsDto>> GetPagedDetailsByProductIdAsync(
        long productId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
}
