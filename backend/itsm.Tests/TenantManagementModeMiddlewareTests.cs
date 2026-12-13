using System.Security.Claims;
using itsm.WebApi.Configuration;
using itsm.WebApi.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace itsm.Tests;

public class TenantManagementModeMiddlewareTests
{
    [Fact]
    public async Task HidesTenantManagementRoutesInOnPremiseMode()
    {
        var (context, nextCalled) = CreateContext("/api/tenants");
        var middleware = new TenantManagementModeMiddleware(_ =>
        {
            nextCalled.Called = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, Options.Create(new DeploymentOptions { DeploymentMode = "OnPremise" }));

        Assert.False(nextCalled.Called);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task KeepsLocalTenantSettingsAvailableInOnPremiseMode()
    {
        var (context, nextCalled) = CreateContext("/api/tenants/settings");
        var middleware = new TenantManagementModeMiddleware(_ =>
        {
            nextCalled.Called = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, Options.Create(new DeploymentOptions { DeploymentMode = "OnPremise" }));

        Assert.True(nextCalled.Called);
    }

    [Fact]
    public async Task BlocksTenantAdminRoleAcrossApiInOnPremiseMode()
    {
        var (context, nextCalled) = CreateContext("/api/dashboard/overview");
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Role, "tenant_admin") },
            "test"));
        var middleware = new TenantManagementModeMiddleware(_ =>
        {
            nextCalled.Called = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context, Options.Create(new DeploymentOptions { DeploymentMode = "OnPremise" }));

        Assert.False(nextCalled.Called);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    private static (DefaultHttpContext Context, NextFlag NextCalled) CreateContext(string path)
    {
        return (new DefaultHttpContext { Request = { Path = path } }, new NextFlag());
    }

    private sealed class NextFlag
    {
        public bool Called { get; set; }
    }
}
