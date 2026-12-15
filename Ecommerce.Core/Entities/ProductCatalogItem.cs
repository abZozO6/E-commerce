namespace Ecommerce.Core.Entities;

/// <summary>
/// Lightweight read-model projection for product catalog cards.
/// </summary>
public class ProductCatalogItem
{
    public long ProductId { get; set; }
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public long? BrandId { get; set; }
    public string? BrandName { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int StockQuantity { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? ImageUrl { get; set; }
    public double AverageRating { get; set; }
    public int TotalReviews { get; set; }
}
