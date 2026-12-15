using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.CartItems;

public class AddCartItemDto
{
    [Range(1, long.MaxValue)]
    public long ProductId { get; set; }

    [Range(1, int.MaxValue)]
    public int Quantity { get; set; }
}
