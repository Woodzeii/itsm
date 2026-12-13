using itsm.WebApi.Configuration;
using Microsoft.Extensions.Options;

namespace itsm.WebApi.Middlewares;

public sealed class TenantManagementModeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IOptions<DeploymentOptions> options)
    {
        if (options.Value.IsOnPremise)
        {
            if (context.Request.Path.StartsWithSegments("/api/tenants", out var remainingPath))
            {
                var firstSegment = remainingPath.Value?
                    .Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault();
                if (firstSegment is not ("me" or "settings"))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
            }

            if (context.User.IsInRole("tenant_admin"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }

        await next(context);
    }
}
