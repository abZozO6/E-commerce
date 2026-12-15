using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Products;

public class CreateProductImageDto
{
    [Required]
    [MaxLength(1000)]
    public string ImageUrl { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? AltText { get; set; }

    public bool IsPrimary { get; set; }

    [Range(0, int.MaxValue)]
    public int DisplayOrder { get; set; }
}
