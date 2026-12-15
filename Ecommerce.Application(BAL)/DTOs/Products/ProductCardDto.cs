namespace Ecommerce.Application_BAL_.DTOs.Products;

/// <summary>
/// Public frontend product card representation containing only storefront listing fields.
/// </summary>
public class ProductCardDto
{
    public long ProductId { get; set; }
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public long? BrandId { get; set; }
    public string? BrandName { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public bool InStock { get; set; }
    public string? ImageUrl { get; set; }
    public double AverageRating { get; set; }
    public int TotalReviews { get; set; }
    public DateTime CreatedAt { get; set; }
}
