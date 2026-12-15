namespace Ecommerce.Application_BAL_.DTOs.Products;

/// <summary>
/// Public storefront product details DTO excluding internal concurrency and administrative fields.
/// </summary>
public class PublicProductDetailsDto
{
    public long ProductId { get; set; }
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public long? BrandId { get; set; }
    public string? BrandName { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string SKU { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public bool InStock { get; set; }
    public int? WarrantyMonths { get; set; }
    public string? ImageUrl { get; set; }
    public double AverageRating { get; set; }
    public int TotalReviews { get; set; }
    public DateTime CreatedAt { get; set; }
}
