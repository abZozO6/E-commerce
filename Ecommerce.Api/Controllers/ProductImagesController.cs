using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[ApiController]
[Route("api/products/{productId:long}/images")]
public class ProductImagesController : ControllerBase
{
    private readonly IProductImageService _productImageService;

    public ProductImagesController(IProductImageService productImageService)
    {
        _productImageService = productImageService;
    }

    /// <summary>Gets all images for a product.</summary>
    // GET: api/products/5/images
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<ProductImageDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IEnumerable<ProductImageDto>>> GetByProductId(
        long productId,
        CancellationToken cancellationToken = default)
    {
        var images = await _productImageService.GetByProductIdAsync(productId, cancellationToken);
        return Ok(images);
    }

    /// <summary>Gets the primary image for a product.</summary>
    // GET: api/products/5/images/main
    [HttpGet("main")]
    [ProducesResponseType(typeof(ProductImageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductImageDto>> GetMainImage(
        long productId,
        CancellationToken cancellationToken = default)
    {
        var image = await _productImageService.GetMainImageByProductIdAsync(productId, cancellationToken);

        if (image is null)
            return NotFound();

        return Ok(image);
    }

    /// <summary>Gets a single image for a product by image ID.</summary>
    // GET: api/products/5/images/10
    [HttpGet("{imageId:long}")]
    [ProducesResponseType(typeof(ProductImageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductImageDto>> GetById(
        long productId,
        long imageId,
        CancellationToken cancellationToken = default)
    {
        var image = await _productImageService.GetByIdAsync(imageId, cancellationToken);

        if (image is null || image.ProductId != productId)
            return NotFound();

        return Ok(image);
    }

    /// <summary>Adds an image to a product (Admin only).</summary>
    // POST: api/products/5/images
    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ProducesResponseType(typeof(ProductImageDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductImageDto>> Create(
        long productId,
        CreateProductImageDto dto,
        CancellationToken cancellationToken = default)
    {
        var image = await _productImageService.CreateAsync(productId, dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { productId, imageId = image.ProductImageId },
            image);
    }

    /// <summary>Updates a product image (Admin only).</summary>
    // PUT: api/products/5/images/10
    [Authorize(Roles = "Admin")]
    [HttpPut("{imageId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        long productId,
        long imageId,
        UpdateProductImageDto dto,
        CancellationToken cancellationToken = default)
    {
        bool updated = await _productImageService.UpdateAsync(productId, imageId, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>Sets an existing product image as the main image (Admin only).</summary>
    // PATCH: api/products/5/images/10/main
    [Authorize(Roles = "Admin")]
    [HttpPatch("{imageId:long}/main")]
    [HttpPut("{imageId:long}/main")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetMainImage(
        long productId,
        long imageId,
        CancellationToken cancellationToken = default)
    {
        bool updated = await _productImageService.SetMainImageAsync(productId, imageId, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>Deletes a product image (Admin only).</summary>
    // DELETE: api/products/5/images/10
    [Authorize(Roles = "Admin")]
    [HttpDelete("{imageId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        long productId,
        long imageId,
        CancellationToken cancellationToken = default)
    {
        bool deleted = await _productImageService.DeleteAsync(productId, imageId, cancellationToken);

        if (!deleted)
            return NotFound();

        return NoContent();
    }
}
