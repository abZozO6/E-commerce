using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Categories;

public class CreateCategoryDto
{
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [Range(1, long.MaxValue)]
    public long? ParentCategoryId { get; set; }
}
