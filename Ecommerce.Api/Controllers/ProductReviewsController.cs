using Ecommerce.API.Extensions;
using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[ApiController]
[Route("api/products/{productId:long}/reviews")]
public class ProductReviewsController : ControllerBase
{
    private readonly IProductReviewService _reviewService;

    public ProductReviewsController(IProductReviewService reviewService)
    {
        _reviewService = reviewService;
    }

    /// <summary>Gets paginated reviews for a product.</summary>
    // GET: api/products/5/reviews
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ProductReviewDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<ProductReviewDto>>> GetByProductId(
        long productId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var reviews = await _reviewService.GetPagedByProductIdAsync(productId, pageNumber, pageSize, cancellationToken);
        return Ok(reviews);
    }

    /// <summary>Gets paginated detailed reviews with reviewer information for a product.</summary>
    // GET: api/products/5/reviews/details
    [HttpGet("details")]
    [ProducesResponseType(typeof(PagedResult<ProductReviewDetailsDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<ProductReviewDetailsDto>>> GetDetailsByProductId(
        long productId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var details = await _reviewService.GetPagedDetailsByProductIdAsync(productId, pageNumber, pageSize, cancellationToken);
        return Ok(details);
    }

    /// <summary>Gets the rating summary for a product.</summary>
    // GET: api/products/5/reviews/summary
    [HttpGet("summary")]
    [ProducesResponseType(typeof(ProductRatingSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductRatingSummaryDto>> GetRatingSummary(
        long productId,
        CancellationToken cancellationToken = default)
    {
        var summary = await _reviewService.GetRatingSummaryAsync(productId, cancellationToken);
        return Ok(summary);
    }

    /// <summary>Gets a single review for a product by review ID.</summary>
    // GET: api/products/5/reviews/10
    [HttpGet("{reviewId:long}")]
    [ProducesResponseType(typeof(ProductReviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductReviewDto>> GetById(
        long productId,
        long reviewId,
        CancellationToken cancellationToken = default)
    {
        var review = await _reviewService.GetByIdAsync(reviewId, cancellationToken);

        if (review is null || review.ProductId != productId)
            return NotFound();

        return Ok(review);
    }

    /// <summary>Creates a review for a product as the authenticated user.</summary>
    // POST: api/products/5/reviews
    [Authorize]
    [HttpPost]
    [ProducesResponseType(typeof(ProductReviewDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductReviewDto>> Create(
        long productId,
        CreateProductReviewDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var review = await _reviewService.CreateAsync(productId, userId, dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { productId, reviewId = review.ReviewId },
            review);
    }

    /// <summary>Updates a review written by the authenticated user.</summary>
    // PUT: api/products/5/reviews/10
    [Authorize]
    [HttpPut("{reviewId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        long productId,
        long reviewId,
        UpdateProductReviewDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool updated = await _reviewService.UpdateAsync(productId, reviewId, userId, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>Deletes a review owned by the authenticated user (or any review if Admin).</summary>
    // DELETE: api/products/5/reviews/10
    [Authorize]
    [HttpDelete("{reviewId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        long productId,
        long reviewId,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        bool isAdmin = User.IsInRole("Admin");
        bool deleted = await _reviewService.DeleteAsync(productId, reviewId, userId, isAdmin, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }

    /// <summary>Gets paginated product reviews written by the authenticated user.</summary>
    // GET: api/reviews/my
    [Authorize]
    [HttpGet("/api/reviews/my")]
    [ProducesResponseType(typeof(PagedResult<ProductReviewDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<ProductReviewDto>>> GetMyReviews(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetAuthenticatedUserId(out var userId))
            return Unauthorized();

        var reviews = await _reviewService.GetPagedByUserIdAsync(userId, pageNumber, pageSize, cancellationToken);
        return Ok(reviews);
    }
}
