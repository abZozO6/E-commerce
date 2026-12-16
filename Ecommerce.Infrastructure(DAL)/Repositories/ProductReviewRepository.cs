using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Ecommerce.Core.Entities;
using Ecommerce.Core.Exceptions;
using Ecommerce.Core.Interfaces;
using Ecommerce.Infrastructure_DAL_.Data;
using Microsoft.Data.SqlClient;

namespace Ecommerce.Infrastructure_DAL_.Repositories;

public class ProductReviewRepository : IProductReviewRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public ProductReviewRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory
            ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<ProductReview?> GetByIdAsync(long reviewId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reviewId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ReviewId, ProductId, UserId, Rating, Comment, CreatedAt
            FROM dbo.ProductReviews
            WHERE ReviewId = @ReviewId;
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductReview>(
            new CommandDefinition(sql, new { ReviewId = reviewId }, cancellationToken: cancellationToken));
    }

    public async Task<IEnumerable<ProductReview>> GetByProductIdAsync(long productId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT pr.ReviewId, pr.ProductId, pr.UserId, pr.Rating, pr.Comment, pr.CreatedAt
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0
            ORDER BY pr.CreatedAt DESC, pr.ReviewId DESC;
            """;

        return await connection.QueryAsync<ProductReview>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<ProductReview> Items, int TotalCount)> GetPagedByProductIdAsync(
        long productId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        if (pageNumber < 1) throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");
        if (pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0;

            SELECT pr.ReviewId, pr.ProductId, pr.UserId, pr.Rating, pr.Comment, pr.CreatedAt
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0
            ORDER BY pr.CreatedAt DESC, pr.ReviewId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new { ProductId = productId, Offset = offset, PageSize = pageSize }, cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ProductReview>()).AsList();
        return (items, totalCount);
    }

    public async Task<IEnumerable<ProductReview>> GetByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ReviewId, ProductId, UserId, Rating, Comment, CreatedAt
            FROM dbo.ProductReviews
            WHERE UserId = @UserId
            ORDER BY CreatedAt DESC, ReviewId DESC;
            """;

        return await connection.QueryAsync<ProductReview>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<ProductReview> Items, int TotalCount)> GetPagedByUserIdAsync(
        long userId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
        if (pageNumber < 1) throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");
        if (pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.ProductReviews
            WHERE UserId = @UserId;

            SELECT ReviewId, ProductId, UserId, Rating, Comment, CreatedAt
            FROM dbo.ProductReviews
            WHERE UserId = @UserId
            ORDER BY CreatedAt DESC, ReviewId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new { UserId = userId, Offset = offset, PageSize = pageSize }, cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ProductReview>()).AsList();
        return (items, totalCount);
    }

    public async Task<ProductReview?> GetByProductAndUserAsync(
        long productId,
        long userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT ReviewId, ProductId, UserId, Rating, Comment, CreatedAt
            FROM dbo.ProductReviews
            WHERE ProductId = @ProductId
              AND UserId = @UserId;
            """;

        return await connection.QuerySingleOrDefaultAsync<ProductReview>(
            new CommandDefinition(sql, new { ProductId = productId, UserId = userId }, cancellationToken: cancellationToken));
    }

    public async Task<(double AverageRating, int TotalReviews)> GetRatingSummaryAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT
                COALESCE(AVG(CAST(pr.Rating AS FLOAT)), 0.0) AS AverageRating,
                COUNT(*) AS TotalReviews
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0;
            """;

        var result = await connection.QuerySingleAsync<RatingSummaryRow>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));

        return (result.AverageRating, result.TotalReviews);
    }

    public async Task<long> CreateAsync(ProductReview review, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);

        ValidateReview(review);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO dbo.ProductReviews
                (ProductId, UserId, Rating, Comment, CreatedAt)
            VALUES
                (@ProductId, @UserId, @Rating, @Comment, SYSUTCDATETIME());

            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        try
        {
            return await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(sql, review, cancellationToken: cancellationToken));
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("You have already reviewed this product.");
        }
    }

    public async Task<bool> UpdateAsync(ProductReview review, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);

        ValidateReview(review);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(review.ReviewId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            UPDATE dbo.ProductReviews
            SET Rating = @Rating,
                Comment = @Comment
            WHERE ReviewId = @ReviewId
              AND ProductId = @ProductId
              AND UserId = @UserId;
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(sql, review, cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    public async Task<bool> DeleteAsync(
        long reviewId,
        long userId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reviewId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            DELETE FROM dbo.ProductReviews
            WHERE ReviewId = @ReviewId
              AND (@IsAdmin = 1 OR UserId = @UserId);
            """;

        int rowsAffected = await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { ReviewId = reviewId, UserId = userId, IsAdmin = isAdmin },
                cancellationToken: cancellationToken));

        return rowsAffected > 0;
    }

    public async Task<IEnumerable<ProductReviewDetails>> GetDetailsByProductIdAsync(
        long productId,
        CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT
                pr.ReviewId,
                pr.ProductId,
                pr.UserId,
                pr.Rating,
                pr.Comment,
                pr.CreatedAt,
                u.FullName AS UserFullName
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0
            ORDER BY pr.CreatedAt DESC;
            """;

        return await connection.QueryAsync<ProductReviewDetails>(
            new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }

    public async Task<(IReadOnlyList<ProductReviewDetails> Items, int TotalCount)> GetPagedDetailsByProductIdAsync(
        long productId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        if (pageNumber < 1) throw new ArgumentOutOfRangeException(nameof(pageNumber), "Page number must be at least 1.");
        if (pageSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        long offset = (long)(pageNumber - 1) * pageSize;

        using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0;

            SELECT
                pr.ReviewId,
                pr.ProductId,
                pr.UserId,
                pr.Rating,
                pr.Comment,
                pr.CreatedAt,
                u.FullName AS UserFullName
            FROM dbo.ProductReviews pr
            INNER JOIN dbo.Users u
                ON pr.UserId = u.UserId
            WHERE pr.ProductId = @ProductId
              AND u.IsDeleted = 0
            ORDER BY pr.CreatedAt DESC, pr.ReviewId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        using var grid = await connection.QueryMultipleAsync(
            new CommandDefinition(sql, new { ProductId = productId, Offset = offset, PageSize = pageSize }, cancellationToken: cancellationToken));

        int totalCount = await grid.ReadSingleAsync<int>();
        var items = (await grid.ReadAsync<ProductReviewDetails>()).AsList();
        return (items, totalCount);
    }

    private static void ValidateReview(ProductReview review)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(review.ProductId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(review.UserId);

        if (review.Rating is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(
                nameof(review.Rating),
                "Rating must be between 1 and 5.");
        }

        if (review.Comment?.Length > 1000)
        {
            throw new ArgumentException(
                "Comment cannot exceed 1000 characters.",
                nameof(review.Comment));
        }

        review.Comment = string.IsNullOrWhiteSpace(review.Comment)
            ? null
            : review.Comment.Trim();
    }

    private sealed class RatingSummaryRow
    {
        public double AverageRating { get; set; }
        public int TotalReviews { get; set; }
    }
}
