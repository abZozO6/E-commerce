using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Products;

public class UpdateProductReviewDto
{
    [Range(1, 5)]
    public byte Rating { get; set; }

    [MaxLength(1000)]
    public string? Comment { get; set; }
}
