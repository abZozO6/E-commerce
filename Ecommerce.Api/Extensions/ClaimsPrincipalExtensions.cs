using System.Security.Claims;

namespace Ecommerce.API.Extensions;

public static class ClaimsPrincipalExtensions
{
    public static bool TryGetAuthenticatedUserId(this ClaimsPrincipal? principal, out long userId)
    {
        userId = 0;
        var rawId = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(rawId, out userId) && userId > 0;
    }
}
