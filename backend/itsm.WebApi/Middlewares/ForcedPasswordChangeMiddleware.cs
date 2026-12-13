using System.Security.Claims;
using itsm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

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
        if (path.Equals("/api/auth/session") || path.Equals("/api/auth/change-password"))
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

        var mustChangePassword = await db.Users
            .IgnoreQueryFilters()
            .Where(user => user.Id == userId)
            .Select(user => user.MustChangePassword)
            .FirstOrDefaultAsync(context.RequestAborted);

        if (!mustChangePassword)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(
            new { message = "Сначала необходимо сменить временный пароль." },
            context.RequestAborted);
    }
}
