using itsm.Application.Common.Models;
using itsm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace itsm.WebApi;

// Дополнительные ограничения тенанта применяются после штатной авторизации.
public sealed class DeskAccessFilter(ItsmDbContext db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (!user.IsInRole("tenant_owner") && context.ActionDescriptor is ControllerActionDescriptor action)
        {
            var required = Required(action.ControllerName, action.ActionName, context).ToArray();
            if (required.Length > 0)
            {
                var disabled = await db.Tenants.Where(t => t.Id == db.CurrentTenantId)
                    .Select(t => t.DisabledDeskPermissions).SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                string[] roles = ["admin", "manager", "agent"];
                if (disabled != null && roles.Where(user.IsInRole).Any(role =>
                    required.Any(key => disabled.Contains($"{key}.{role}"))))
                {
                    context.Result = new ObjectResult(new ProblemDetails
                    {
                        Status = 403, Detail = "Действие ограничено матрицей прав Service Desk."
                    }) { StatusCode = 403 };
                    return;
                }
            }
        }
        await next();
    }

    private static IEnumerable<string> Required(string controller, string action, ActionExecutingContext context)
    {
        if (controller == "Tickets")
        {
            switch (action)
            {
                case "GetQueue": yield return "queue"; break;
                case "Assign": case "AutoAssign": yield return "assign"; break;
                case "AcceptEscalation":
                    yield return "accept";
                    if (context.ActionArguments.Values.OfType<AcceptEscalationRequest>().Any(r => r.AssigneeId != null))
                        yield return "assign";
                    break;
                case "RejectEscalation": yield return "reject"; break;
                case "Update":
                    var update = context.ActionArguments.Values.OfType<UpdateTicketRequest>().SingleOrDefault();
                    if (update?.Priority != null) yield return "priority";
                    if (update != null && update.AssigneeId.ValueKind != System.Text.Json.JsonValueKind.Undefined)
                        yield return "assign";
                    break;
            }
        }
        if (HttpMethods.IsGet(context.HttpContext.Request.Method)) yield break;
        if (controller == "Users") yield return "users";
        if (controller is "SlaSettings" or "SlaPolicies" or "TicketTypes" or "CriticalityLevels") yield return "sla";
        if (controller == "ServiceDeskSettings" &&
            context.ActionArguments.Values.OfType<UpdateServiceDeskSettingsRequest>().FirstOrDefault() is { } request &&
            (request.SlaEnabled != null || request.SlaMode != null || request.Calendar != null ||
             request.WorkingHours != null || request.WorkingDays != null || request.Holidays != null ||
             request.TicketTypes != null || request.Criticalities != null || request.PortalSlaFields != null ||
             request.Statuses != null || request.StatusTransitions != null))
            yield return "sla";
    }
}
