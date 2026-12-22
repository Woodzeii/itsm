using System.Security.Claims;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using itsm.WebApi.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace itsm.Tests;

public class ForcedPasswordChangeMiddlewareTests
{
    [Fact]
    public async Task BlocksProtectedApiCallsUntilPasswordChanges()
    {
        var options = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new ItsmDbContext(options);
        db.Users.Add(new User
        {
            Username = "owner",
            Email = "owner@example.test",
            MustChangePassword = true,
        });
        await db.SaveChangesAsync();

        var nextCalled = false;
        var middleware = new ForcedPasswordChangeMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/tenants";
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.NameIdentifier, "1") },
            "test"));

        await middleware.InvokeAsync(context, db);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/session")]
    [InlineData("/api/auth/change-password")]
    [InlineData("/api/auth/password-requirements")]
    public async Task AllowsSessionAndPasswordChangeRoutes(string path)
    {
        var options = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new ItsmDbContext(options);
        db.Users.Add(new User
        {
            Username = "owner",
            Email = "owner@example.test",
            MustChangePassword = true,
        });
        await db.SaveChangesAsync();

        var nextCalled = false;
        var middleware = new ForcedPasswordChangeMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.NameIdentifier, "1") },
            "test"));

        await middleware.InvokeAsync(context, db);

        Assert.True(nextCalled);
    }
}
