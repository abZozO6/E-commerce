using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Products;

public class UpsertProductSpecificationDto
{
    [Required]
    [MaxLength(100)]
    public string SpecName { get; set; } = string.Empty;

    [Required]
    [MaxLength(500)]
    public string SpecValue { get; set; } = string.Empty;

    [Range(0, int.MaxValue)]
    public int DisplayOrder { get; set; }
}
