using System.ComponentModel.DataAnnotations;

namespace Ecommerce.Application_BAL_.DTOs.Users;

public class UpdateUserRoleDto
{
    [Required]
    [MaxLength(20)]
    [RegularExpression(@"^(?i)\s*(Customer|Admin)\s*$", ErrorMessage = "Role must be 'Customer' or 'Admin'.")]
    public string Role { get; set; } = string.Empty;
}
