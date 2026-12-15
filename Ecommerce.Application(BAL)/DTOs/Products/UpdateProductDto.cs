using System.ComponentModel.DataAnnotations;
using Ecommerce.Application_BAL_.Helpers;

namespace Ecommerce.Application_BAL_.DTOs.Products;

public class UpdateProductDto
{
    [Range(1, long.MaxValue)]
    public long CategoryId { get; set; }

    [Range(1, long.MaxValue)]
    public long? BrandId { get; set; }

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    [Range(typeof(decimal), "0", "9999999999999999.99")]
    [MaxDecimalPlaces(2)]
    public decimal Price { get; set; }

    [Range(0, int.MaxValue)]
    public int? WarrantyMonths { get; set; }

    public bool IsActive { get; set; } = true;

    [Required]
    public string RowVersion { get; set; } = string.Empty;
}
