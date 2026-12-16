using Ecommerce.Application_BAL_.DTOs.Common;
using Ecommerce.Application_BAL_.DTOs.Products;
using Ecommerce.Application_BAL_.Interfaces;
using Ecommerce.Application_BAL_.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ecommerce.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController : ControllerBase
{
    private readonly IProductService _productService;

    public ProductsController(IProductService productService)
    {
        _productService = productService;
    }

    /// <summary>
    /// Returns a paginated, filtered, and sorted public product catalog.
    /// </summary>
    [AllowAnonymous]
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ProductCardDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<ProductCardDto>>> GetCatalog(
        [FromQuery] long? categoryId = null,
        [FromQuery] long? brandId = null,
        [FromQuery] string? searchTerm = null,
        [FromQuery] decimal? minPrice = null,
        [FromQuery] decimal? maxPrice = null,
        [FromQuery] bool? inStock = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] int pageNumber = ProductService.DefaultPageNumber,
        [FromQuery] int pageSize = ProductService.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _productService.GetCatalogAsync(
            categoryId,
            brandId,
            searchTerm,
            minPrice,
            maxPrice,
            inStock,
            sortBy,
            pageNumber,
            pageSize,
            cancellationToken);

        return Ok(result);
    }

    /// <summary>
    /// Admin-only paginated listing of all products including inactive items.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("all")]
    [ProducesResponseType(typeof(PagedResult<ProductDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<ProductDto>>> GetAll(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var products = await _productService.GetAllPagedAsync(pageNumber, pageSize, cancellationToken);
        return Ok(products);
    }

    /// <summary>
    /// Admin-only lookup of a product by ID including inactive items.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("admin/{id:long}")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetByIdForAdmin(long id, CancellationToken cancellationToken = default)
    {
        var product = await _productService.GetByIdForAdminAsync(id, cancellationToken);

        if (product is null)
            return NotFound();

        return Ok(product);
    }

    /// <summary>
    /// Returns public details for an active, visible product by ID.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(PublicProductDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicProductDetailsDto>> GetById(long id, CancellationToken cancellationToken = default)
    {
        var product = await _productService.GetByIdAsync(id, cancellationToken);

        if (product is null)
            return NotFound();

        return Ok(product);
    }

    /// <summary>
    /// Returns public details for an active, visible product by slug.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("slug/{slug}")]
    [ProducesResponseType(typeof(PublicProductDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicProductDetailsDto>> GetBySlug(string slug, CancellationToken cancellationToken = default)
    {
        var product = await _productService.GetBySlugAsync(slug, cancellationToken);

        if (product is null)
            return NotFound();

        return Ok(product);
    }

    /// <summary>
    /// Admin-only full product details including inactive items and concurrency token.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("admin/{id:long}/details")]
    [ProducesResponseType(typeof(ProductDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDetailsDto>> GetDetailsByIdForAdmin(long id, CancellationToken cancellationToken = default)
    {
        var details = await _productService.GetDetailsByIdForAdminAsync(id, cancellationToken);

        if (details is null)
            return NotFound();

        return Ok(details);
    }

    /// <summary>
    /// Returns public details for an active, visible product by ID.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("{id:long}/details")]
    [ProducesResponseType(typeof(PublicProductDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicProductDetailsDto>> GetDetailsById(long id, CancellationToken cancellationToken = default)
    {
        var details = await _productService.GetDetailsByIdAsync(id, cancellationToken);

        if (details is null)
            return NotFound();

        return Ok(details);
    }

    /// <summary>
    /// Admin-only endpoint to create a new product.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductDto>> Create(CreateProductDto dto, CancellationToken cancellationToken = default)
    {
        var product = await _productService.CreateAsync(dto, cancellationToken);

        return CreatedAtAction(
            nameof(GetById),
            new { id = product.ProductId },
            product);
    }

    /// <summary>
    /// Admin-only endpoint to update an existing product with optimistic concurrency (RowVersion).
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(long id, UpdateProductDto dto, CancellationToken cancellationToken = default)
    {
        bool updated = await _productService.UpdateAsync(id, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Admin-only endpoint to adjust product inventory stock atomically with RowVersion.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPatch("{id:long}/stock")]
    [HttpPut("{id:long}/stock")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AdjustStock(long id, AdjustStockDto dto, CancellationToken cancellationToken = default)
    {
        bool updated = await _productService.AdjustStockAsync(id, dto, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }

    /// <summary>
    /// Admin-only endpoint to activate or deactivate a product.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPatch("{id:long}/status")]
    [HttpPut("{id:long}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetActiveStatus(
        long id,
        [FromBody] bool isActive,
        CancellationToken cancellationToken = default)
    {
        bool updated = await _productService.SetActiveStatusAsync(id, isActive, cancellationToken);

        if (!updated)
            return NotFound();

        return NoContent();
    }
}
