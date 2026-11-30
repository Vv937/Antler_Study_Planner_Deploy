using System.Security.Claims;

namespace WebApplication1.Security;

public sealed class CurrentUserContext(IHttpContextAccessor httpContextAccessor)
{
    public string? UserId =>
        httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
}
