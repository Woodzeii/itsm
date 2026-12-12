using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/escalation-rules")]
[Authorize(Roles = "admin,tenant_owner")]
public sealed class EscalationRulesController(ITicketService service) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Получить правила эскалации по типам заявок")]
    [ProducesResponseType(typeof(IReadOnlyList<EscalationRuleResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<EscalationRuleResponse>>> GetAll(CancellationToken ct)
        => Ok(await service.GetEscalationRulesAsync(ct));

    [HttpGet("eligible-managers")]
    [EndpointSummary("Получить активных инженеров и менеджеров для правил эскалации")]
    [ProducesResponseType(typeof(IReadOnlyList<EscalationManagerOption>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<EscalationManagerOption>>> GetEligibleManagers(CancellationToken ct)
        => Ok(await service.GetEscalationManagerOptionsAsync(ct));

    [HttpPut("{ticketTypeId:int}")]
    [EndpointSummary("Настроить правило эскалации для типа заявки")]
    [ProducesResponseType(typeof(EscalationRuleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EscalationRuleResponse>> Update(
        int ticketTypeId,
        [FromBody] UpdateEscalationRuleRequest request,
        CancellationToken ct)
    {
        try
        {
            var updated = await service.SetEscalationRuleAsync(ticketTypeId, request, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Title = "Некорректное правило эскалации",
                Detail = ex.Message,
                Status = StatusCodes.Status400BadRequest,
            });
        }
    }
}
