using System.Security.Claims;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/tickets")]
[Authorize]
public sealed class TicketsController(ITicketService service) : ControllerBase
{
    private const long MaxAttachmentSizeBytes = 10 * 1024 * 1024;
    private const int MaxTimelinePageSize = 100;

    [HttpGet]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Получить очередь заявок")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TicketResponse>>> GetQueue(
        [FromQuery] bool includeClosed = false,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? statusCodes = null,
        CancellationToken ct = default)
        => Ok(await service.GetQueueAsync(includeClosed, status, search, statusCodes, ct));

    [HttpGet("mine")]
    [EndpointSummary("Получить заявки текущего пользователя")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TicketResponse>>> GetMyTickets(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        return Ok(await service.GetMyTicketsAsync(userId, ct));
    }

    [HttpGet("portal-types")]
    [EndpointSummary("Получить доступные на портале типы заявок")]
    [ProducesResponseType(typeof(IReadOnlyList<PortalTicketTypeResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PortalTicketTypeResponse>>> GetPortalTypes(CancellationToken ct)
        => Ok(await service.GetPortalTicketTypesAsync(ct));

    [HttpGet("repair-assets")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Получить активы пользователя, доступные для заявки на ремонт")]
    [ProducesResponseType(typeof(IReadOnlyList<RepairAssetOptionResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RepairAssetOptionResponse>>> GetRepairAssets(CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        return Ok(await service.GetRepairAssetsAsync(userId, ct));
    }

    [HttpGet("lookups")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Получить типы и статусы заявок")]
    [ProducesResponseType(typeof(TicketLookupsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TicketLookupsResponse>> GetLookups(CancellationToken ct)
        => Ok(await service.GetLookupsAsync(ct));

    [HttpGet("requesters")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Получить пользователей, доступных для выбора в качестве заявителя")]
    [ProducesResponseType(typeof(IReadOnlyList<RequesterOptionResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RequesterOptionResponse>>> GetRequesters(CancellationToken ct)
        => Ok(await service.GetRequesterOptionsAsync(ct));

    [HttpGet("{ticketRef}")]
    [EndpointSummary("Получить заявку по идентификатору")]
    [ProducesResponseType(typeof(TicketResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketResponse>> GetById(string ticketRef, CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();

        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var ticket = await service.GetByIdAsync(id, userId, IsStaff(), ct);
        return ticket is null ? NotFound() : Ok(ticket);
    }

    [HttpPost]
    [EndpointSummary("Создать заявку")]
    [ProducesResponseType(typeof(TicketResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TicketResponse>> Create(
        [FromBody] CreateTicketRequest request,
        CancellationToken ct)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var created = await service.CreateAsync(request, userId, IsStaff(), User.IsInRole("agent"), ct);
            return CreatedAtAction(nameof(GetById), new { ticketRef = created.TicketNumber }, created);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректная заявка", Detail = ex.Message, Status = 400 });
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Заявку нельзя создать", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpPut("{ticketRef}")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Изменить заявку")]
    [ProducesResponseType(typeof(TicketResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketResponse>> Update(
        string ticketRef,
        [FromBody] UpdateTicketRequest request,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var updated = await service.UpdateAsync(id, request, userId, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректные данные заявки", Detail = ex.Message, Status = 400 });
        }
    }

    [HttpPut("{ticketRef}/status")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Изменить статус заявки")]
    [ProducesResponseType(typeof(TicketResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TicketResponse>> ChangeStatus(
        string ticketRef,
        [FromBody] ChangeTicketStatusRequest request,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var updated = await service.ChangeStatusAsync(id, request, userId, UserRoles(), ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (FieldValidationException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            return ValidationProblem(ModelState);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректный переход статуса", Detail = ex.Message, Status = 400 });
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Переход статуса невозможен", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpPost("{ticketRef}/review")]
    [Authorize(Roles = "portal_user")]
    [EndpointSummary("Принять или вернуть заявку на доработку")]
    [ProducesResponseType(typeof(TicketResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TicketResponse>> ReviewPortalTicket(
        string ticketRef,
        [FromBody] ReviewPortalTicketRequest request,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        try
        {
            var updated = await service.ReviewPortalTicketAsync(id, request, userId, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректная проверка заявки", Detail = ex.Message, Status = 400 });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Проверка заявки невозможна", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpPost("{ticketRef}/auto-assign")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Автоматически распределить заявку на наименее загруженного инженера")]
    [ProducesResponseType(typeof(AutoAssignResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AutoAssignResponse>> AutoAssign(string ticketRef, CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();

        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        try
        {
            var result = await service.AutoAssignAsync(id, actorId, ct);
            return result is null ? NotFound() : Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Автораспределение невозможно", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpGet("assignment-setting")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Получить режим назначения исполнителей")]
    [ProducesResponseType(typeof(AssignmentSettingResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AssignmentSettingResponse>> GetAssignmentSetting(CancellationToken ct)
        => Ok(await service.GetAssignmentSettingAsync(ct));

    [HttpPut("assignment-setting")]
    [Authorize(Roles = "admin,tenant_owner")]
    [EndpointSummary("Изменить режим назначения исполнителей")]
    [ProducesResponseType(typeof(AssignmentSettingResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AssignmentSettingResponse>> UpdateAssignmentSetting(
        [FromBody] UpdateAssignmentSettingRequest request,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        return Ok(await service.UpdateAssignmentSettingAsync(request, ct));
    }

    [HttpPost("{ticketRef}/assign")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Назначить исполнителя заявки")]
    [ProducesResponseType(typeof(TicketResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketResponse>> Assign(
        string ticketRef,
        [FromBody] AssignTicketRequest request,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        try
        {
            var updated = await service.AssignAsync(id, request, actorId, ct);
            return updated is null ? NotFound() : Ok(updated);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректный исполнитель", Detail = ex.Message, Status = 400 });
        }
    }

    [HttpGet("assignment-history")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    public async Task<ActionResult<IReadOnlyList<AssignmentHistoryItem>>> GetAssignmentHistory(
        [FromQuery] int? assigneeId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken ct)
        => Ok(await service.GetAssignmentHistoryAsync(assigneeId, from, to, ct));

    [HttpGet("assignment-groups")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    public async Task<ActionResult<IReadOnlyList<AgentGroupOption>>> GetAssignmentGroups(CancellationToken ct)
        => Ok(await service.GetAgentGroupsAsync(ct));

    [HttpPost("{ticketRef}/escalate")]
    [EndpointSummary("Запустить ручную эскалацию заявки")]
    [ProducesResponseType(typeof(TicketEscalationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TicketEscalationResponse>> Escalate(string ticketRef, CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();

        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        try
        {
            var escalation = await service.EscalateAsync(id, actorId, ct);
            return escalation is null ? NotFound() : Ok(escalation);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Эскалация невозможна", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpGet("{ticketRef}/escalations")]
    [EndpointSummary("Получить историю эскалаций заявки")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketEscalationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<TicketEscalationResponse>>> GetEscalations(string ticketRef, CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();

        var escalations = await service.GetTicketEscalationsAsync(id, ct);
        return escalations is null ? NotFound() : Ok(escalations);
    }

    [HttpPost("{ticketRef}/escalation/reject")]
    [Authorize(Roles = "admin,tenant_owner,manager")]
    public async Task<IActionResult> RejectEscalation(string ticketRef, RejectEscalationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();
        if (await service.ResolveTicketIdAsync(ticketRef, ct) is not int id)
            return NotFound();

        try
        {
            var isAdmin = User.IsInRole("admin") || User.IsInRole("tenant_owner");
            return await service.RejectEscalationAsync(id, request, actorId, ct, isAdmin) ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Эскалацию нельзя отклонить", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpPost("{ticketRef}/escalation/accept")]
    [Authorize(Roles = "admin,tenant_owner,manager")]
    [EndpointSummary("Принять эскалацию под контроль")]
    [ProducesResponseType(typeof(TicketEscalationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TicketEscalationResponse>> AcceptEscalation(
        string ticketRef,
        [FromBody] AcceptEscalationRequest request,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var isAdmin = User.IsInRole("admin") || User.IsInRole("tenant_owner");

        try
        {
            var escalation = await service.AcceptEscalationAsync(id, request, actorId, isAdmin, ct);
            return escalation is null ? NotFound() : Ok(escalation);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ProblemDetails { Title = "Эскалацию нельзя принять", Detail = ex.Message, Status = 409 });
        }
    }

    [HttpGet("{ticketRef}/messages")]
    [EndpointSummary("Получить сообщения заявки")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketMessageResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<TicketMessageResponse>>> GetMessages(
        string ticketRef,
        CancellationToken ct,
        [FromQuery] int? skip,
        [FromQuery] int? take)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        if (skip < 0 || take is < 1 or > MaxTimelinePageSize)
            return BadRequest(new ProblemDetails { Title = "Некорректная страница", Detail = $"skip должен быть неотрицательным, а take — от 1 до {MaxTimelinePageSize}.", Status = 400 });

        var isPaged = skip.HasValue || take.HasValue;
        var messages = await service.GetMessagesAsync(
            id,
            userId,
            IsStaff(),
            ct,
            isPaged ? skip ?? 0 : null,
            isPaged ? take ?? 30 : null);
        return messages is null ? NotFound() : Ok(messages);
    }

    [HttpGet("{ticketRef}/history")]
    [EndpointSummary("Получить историю изменений заявки")]
    [ProducesResponseType(typeof(IReadOnlyList<TicketHistoryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<TicketHistoryResponse>>> GetHistory(
        string ticketRef,
        CancellationToken ct,
        [FromQuery] int? skip,
        [FromQuery] int? take)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        if (skip < 0 || take is < 1 or > MaxTimelinePageSize)
            return BadRequest(new ProblemDetails { Title = "Некорректная страница", Detail = $"skip должен быть неотрицательным, а take — от 1 до {MaxTimelinePageSize}.", Status = 400 });

        var isPaged = skip.HasValue || take.HasValue;
        var history = await service.GetHistoryAsync(
            id,
            userId,
            IsStaff(),
            ct,
            isPaged ? skip ?? 0 : null,
            isPaged ? take ?? 30 : null);
        return history is null ? NotFound() : Ok(history);
    }

    [HttpPost("{ticketRef}/messages")]
    [EndpointSummary("Добавить сообщение к заявке")]
    [ProducesResponseType(typeof(TicketMessageResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketMessageResponse>> CreateMessage(
        string ticketRef,
        [FromBody] CreateTicketMessageRequest request,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var authorId))
            return Unauthorized();

        try
        {
            var message = await service.CreateMessageAsync(id, request, authorId, IsStaff(), ct);
            return message is null
                ? NotFound()
                : CreatedAtAction(nameof(GetMessages), new { ticketRef = id.ToString() }, message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректное сообщение", Detail = ex.Message, Status = 400 });
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbidWithProblem(ex.Message);
        }
    }

    [HttpPost("{ticketRef}/attachments")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxAttachmentSizeBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAttachmentSizeBytes + 64 * 1024)]
    [EndpointSummary("Загрузить вложение для сообщения заявки")]
    [ProducesResponseType(typeof(TicketAttachmentUploadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketAttachmentUploadResponse>> UploadAttachment(
        string ticketRef,
        [FromForm] IFormFile? file,
        CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();
        if (!TryGetUserId(out var userId))
            return Unauthorized();
        if (file is null)
            return BadRequest(new ProblemDetails { Title = "Файл не передан", Status = 400 });
        if (file.Length is <= 0 or > MaxAttachmentSizeBytes)
            return BadRequest(new ProblemDetails
            {
                Title = "Недопустимый размер файла",
                Detail = "Размер вложения должен быть от 1 байта до 10 МБ.",
                Status = 400
            });

        try
        {
            await using var content = file.OpenReadStream();
            var upload = await service.UploadAttachmentAsync(
                id, userId, IsStaff(), file.FileName, content, file.Length, ct);
            return upload is null ? NotFound() : Ok(upload);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректное вложение", Detail = ex.Message, Status = 400 });
        }
    }

    [HttpGet("{ticketRef}/attachments/{attachmentId:int}")]
    [EndpointSummary("Скачать вложение из сообщения заявки")]
    [Produces("application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadAttachment(string ticketRef, int attachmentId, CancellationToken ct)
    {
        var resolvedId = await service.ResolveTicketIdAsync(ticketRef, ct);
        if (resolvedId is not int id)
            return NotFound();

        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var attachment = await service.OpenAttachmentAsync(id, attachmentId, userId, IsStaff(), ct);
        if (attachment is null)
            return NotFound();

        return File(attachment.Content, "application/octet-stream", attachment.FileName);
    }

    [HttpGet("/api/assets/{id:int}/tickets")]
    [Authorize(Roles = "admin,tenant_owner,manager,agent")]
    [EndpointSummary("Получить историю заявок по активу")]
    [ProducesResponseType(typeof(IReadOnlyList<AssetTicketHistoryItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AssetTicketHistoryItem>>> GetAssetTicketHistory(
        int id,
        [FromQuery] string? search,
        [FromQuery] int? typeId,
        [FromQuery] int? statusId,
        [FromQuery] int? criticalityLevelId,
        [FromQuery] int? assigneeId,
        [FromQuery] DateOnly? dateFrom,
        [FromQuery] DateOnly? dateTo,
        CancellationToken ct)
    {
        try
        {
            var tickets = await service.GetAssetTicketHistoryAsync(
                id, search, typeId, statusId, criticalityLevelId, assigneeId, dateFrom, dateTo, ct);
            return tickets is null ? NotFound() : Ok(tickets);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails { Title = "Некорректный период", Detail = ex.Message, Status = 400 });
        }
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue("Id") ?? User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);

    private bool IsStaff() =>
        User.IsInRole("admin") || User.IsInRole("tenant_owner") || User.IsInRole("manager") || User.IsInRole("agent");

    private IReadOnlyCollection<string> UserRoles() =>
        User.FindAll(ClaimTypes.Role).Select(claim => claim.Value).ToArray();

    private ObjectResult ForbidWithProblem(string detail) =>
        StatusCode(403, new ProblemDetails { Title = "Недостаточно прав", Detail = detail, Status = 403 });
}
