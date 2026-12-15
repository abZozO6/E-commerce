using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.CartItems;

public class UpdateCartItemQuantityDto
{
    [Range(1, int.MaxValue)]
    public int Quantity { get; set; }
}
