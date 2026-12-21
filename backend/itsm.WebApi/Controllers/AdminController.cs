using itsm.Application.Common.Models;
using itsm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "tenant_owner,admin")]
public class AdminController(ItsmDbContext db) : ControllerBase
{
    [HttpGet("audit-log")]
    public async Task<ActionResult<AuditLogEntryDto[]>> GetAuditLog(CancellationToken ct)
        => Ok(await db.AuditLogs.AsNoTracking()
            .Where(item => item.EntityType == DeskAuditFilter.Entity && item.EntityId == db.CurrentTenantId)
            .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
            .Take(200)
            .Select(item => new AuditLogEntryDto
            {
                Id = item.Id, EntityId = item.EntityId, EntityType = item.EntityType,
                UserId = item.UserId, UserFullName = item.User == null ? null :
                    item.User.FullName == "" ? item.User.Username : item.User.FullName,
                Action = item.Action, CreatedAt = item.CreatedAt,
                OldValues = item.OldValues, NewValues = item.NewValues
            }).ToArrayAsync(ct));
}
