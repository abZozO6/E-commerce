using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Brands;

public class UpdateBrandDto
{
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string? LogoUrl { get; set; }

    public bool IsActive { get; set; }
}
