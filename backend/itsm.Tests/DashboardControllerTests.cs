using itsm.Application.Common.Models;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using itsm.WebApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace itsm.Tests;

public sealed class DashboardControllerTests
{
    [Fact]
    public async Task GetOverview_CountsActiveSlaBreachesAndSplitsResolvedTicketsByDeadline()
    {
        var options = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetCurrentTenantId(1);
        await using var db = new ItsmDbContext(options, tenantContext);
        await db.Database.EnsureCreatedAsync();

        var now = DateTimeOffset.UtcNow;
        var timeZone = TimeZoneInfo.Local;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        var localNoon = today.ToDateTime(new TimeOnly(12, 0));
        var resolutionDate = new DateTimeOffset(localNoon, timeZone.GetUtcOffset(localNoon)).ToUniversalTime();
        var openStatus = await db.TicketStatuses.SingleAsync(status => status.Code == "new");
        var closedStatus = await db.TicketStatuses.SingleAsync(status => status.Code == "closed");
        db.Tickets.AddRange(
            CreateTicket(1, openStatus, now, slaReactionDeadline: now.AddMinutes(-5)),
            CreateTicket(
                2,
                openStatus,
                now,
                slaReactionDeadline: now.AddMinutes(-5),
                isSlaPaused: true,
                slaPausedAt: now.AddMinutes(-10)),
            CreateTicket(
                3,
                openStatus,
                now,
                slaReactionDeadline: now.AddMinutes(-15),
                isSlaPaused: true,
                slaPausedAt: now.AddMinutes(-10)),
            CreateTicket(
                4,
                openStatus,
                now,
                slaResolutionDeadline: now.AddMinutes(-5)),
            CreateTicket(
                5,
                closedStatus,
                now,
                actualResolutionTime: resolutionDate,
                slaResolutionDeadline: resolutionDate.AddMinutes(-1),
                slaResolutionElapsedMinutes: 101,
                slaResolutionTimeMinutes: 100),
            CreateTicket(
                6,
                closedStatus,
                now,
                actualResolutionTime: resolutionDate,
                slaResolutionDeadline: resolutionDate.AddMinutes(1),
                slaResolutionElapsedMinutes: 99,
                slaResolutionTimeMinutes: 100));
        await db.SaveChangesAsync();

        var controller = new DashboardController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };

        var result = await controller.GetOverview(7, timeZone.Id, CancellationToken.None);
        var response = Assert.IsType<DashboardOverviewResponse>(
            Assert.IsType<OkObjectResult>(result.Result).Value);

        Assert.Equal(3, response.Metrics.Single(metric => metric.Key == "overdueSla").Value);
        Assert.True(response.RecentTickets.Single(ticket => ticket.Id == 1).SlaOverdue);
        Assert.False(response.RecentTickets.Single(ticket => ticket.Id == 2).SlaOverdue);
        Assert.True(response.RecentTickets.Single(ticket => ticket.Id == 3).SlaOverdue);
        Assert.True(response.RecentTickets.Single(ticket => ticket.Id == 4).SlaOverdue);
        Assert.True(response.RecentTickets.Single(ticket => ticket.Id == 5).SlaOverdue);
        Assert.False(response.RecentTickets.Single(ticket => ticket.Id == 6).SlaOverdue);

        Assert.Equal(7, response.Series.Count);
        Assert.Equal(today.AddDays(-6), response.Series[0].Date);
        Assert.Equal(today, response.Series[^1].Date);
        var resolved = Assert.Single(response.Series, point => point.Date == today);
        Assert.Equal(1, resolved.ResolvedOnTime);
        Assert.Equal(1, resolved.ResolvedOverdue);

        var monthResult = await controller.GetOverview(30, timeZone.Id, CancellationToken.None);
        var monthResponse = Assert.IsType<DashboardOverviewResponse>(
            Assert.IsType<OkObjectResult>(monthResult.Result).Value);
        Assert.InRange(monthResponse.Series.Count, 4, 6);
        Assert.Equal(1, monthResponse.Series[0].Date.Day);
        Assert.Equal(DateTime.DaysInMonth(today.Year, today.Month), monthResponse.Series[^1].EndDate.Day);

        var quarterResult = await controller.GetOverview(90, timeZone.Id, CancellationToken.None);
        var quarterResponse = Assert.IsType<DashboardOverviewResponse>(
            Assert.IsType<OkObjectResult>(quarterResult.Result).Value);
        Assert.Equal(3, quarterResponse.Series.Count);
        Assert.Equal(today.Month, quarterResponse.Series[^1].Date.Month);
        Assert.Equal(DateTime.DaysInMonth(today.Year, today.Month), quarterResponse.Series[^1].EndDate.Day);
    }

    private static Ticket CreateTicket(
        int id,
        TicketStatus status,
        DateTimeOffset now,
        DateTimeOffset? slaReactionDeadline = null,
        DateTimeOffset? slaResolutionDeadline = null,
        bool isSlaPaused = false,
        DateTimeOffset? slaPausedAt = null,
        DateTimeOffset? actualResolutionTime = null,
        decimal? slaResolutionElapsedMinutes = null,
        int? slaResolutionTimeMinutes = null) =>
        new()
        {
            Id = id,
            TenantId = 1,
            TicketNumber = $"T-{id}",
            Title = $"Ticket {id}",
            StatusId = status.Id,
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
            SlaReactionDeadline = slaReactionDeadline,
            SlaResolutionDeadline = slaResolutionDeadline,
            IsSlaPaused = isSlaPaused,
            SlaPausedAt = slaPausedAt,
            ActualResolutionTime = actualResolutionTime,
            SlaResolutionElapsedMinutes = slaResolutionElapsedMinutes,
            SlaResolutionTimeMinutes = slaResolutionTimeMinutes
        };
}
