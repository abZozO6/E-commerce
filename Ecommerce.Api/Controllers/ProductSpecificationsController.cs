using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[ApiController]
[Route("api/products/{productId:long}/specifications")]
public class ProductSpecificationsController : ControllerBase
{
    private readonly IProductSpecificationService _specificationService;

    public ProductSpecificationsController(IProductSpecificationService specificationService)
    {
        _specificationService = specificationService;
    }

    /// <summary>Gets all specifications for a product.</summary>
    // GET: api/products/5/specifications
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<ProductSpecificationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IEnumerable<ProductSpecificationDto>>> GetByProductId(
        long productId,
        CancellationToken cancellationToken = default)
    {
        var specs = await _specificationService.GetByProductIdAsync(productId, cancellationToken);
        return Ok(specs);
    }

    /// <summary>Gets a single specification for a product by specification ID.</summary>
    // GET: api/products/5/specifications/10
    [HttpGet("{specId:long}")]
    [ProducesResponseType(typeof(ProductSpecificationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductSpecificationDto>> GetById(
        long productId,
        long specId,
        CancellationToken cancellationToken = default)
    {
        var spec = await _specificationService.GetByIdAsync(specId, cancellationToken);

        if (spec is null || spec.ProductId != productId)
            return NotFound();

        return Ok(spec);
    }

    /// <summary>Creates or updates a single specification for a product (Admin only).</summary>
    // POST: api/products/5/specifications
    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ProducesResponseType(typeof(ProductSpecificationDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductSpecificationDto>> Upsert(
        long productId,
        UpsertProductSpecificationDto dto,
        CancellationToken cancellationToken = default)
    {
        var spec = await _specificationService.UpsertAsync(productId, dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { productId, specId = spec.SpecId },
            spec);
    }

    /// <summary>Replaces all specifications for a product (Admin only).</summary>
    // PUT: api/products/5/specifications (Bulk Replace)
    [Authorize(Roles = "Admin")]
    [HttpPut]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReplaceAll(
        long productId,
        IEnumerable<UpsertProductSpecificationDto> specifications,
        CancellationToken cancellationToken = default)
    {
        bool replaced = await _specificationService.ReplaceProductSpecificationsAsync(productId, specifications, cancellationToken);

        if (!replaced)
            return NotFound();

        return NoContent();
    }

    /// <summary>Updates a single specification for a product (Admin only).</summary>
    // PUT: api/products/5/specifications/10
    [Authorize(Roles = "Admin")]
    [HttpPut("{specId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        long productId,
        long specId,
        UpsertProductSpecificationDto dto,
        CancellationToken cancellationToken = default)
    {
        bool updated = await _specificationService.UpdateAsync(productId, specId, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>Deletes a single specification for a product (Admin only).</summary>
    // DELETE: api/products/5/specifications/10
    [Authorize(Roles = "Admin")]
    [HttpDelete("{specId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        long productId,
        long specId,
        CancellationToken cancellationToken = default)
    {
        bool deleted = await _specificationService.DeleteAsync(productId, specId, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }
}
