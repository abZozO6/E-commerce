using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Users;

public class UpdateUserStatusDto
{
    [Required]
    public bool? IsActive { get; set; }
}
