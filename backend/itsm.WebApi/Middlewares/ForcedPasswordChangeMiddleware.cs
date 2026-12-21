using System.Security.Claims;
using itsm.Infrastructure.Persistence;

namespace itsm.WebApi.Middlewares;

public sealed class ForcedPasswordChangeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ItsmDbContext db)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var path = context.Request.Path;
        if (path.Equals("/api/auth/session") || path.Equals("/api/auth/change-password")
            || path.Equals("/api/auth/password-requirements"))
        {
            await next(context);
            return;
        }

        var userIdClaim = context.User.FindFirst("Id")?.Value
            ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? context.User.FindFirst("sub")?.Value;
        if (!int.TryParse(userIdClaim, out var userId))
        {
            await next(context);
            return;
        }

        if (!await db.RequiresPasswordChangeAsync(userId, context.RequestAborted))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(
            new { code = "password_change_required", message = "Сначала необходимо сменить пароль." },
            context.RequestAborted);
    }
}
