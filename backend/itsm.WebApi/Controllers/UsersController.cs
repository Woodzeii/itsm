using FluentValidation;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using itsm.WebApi.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(Roles = "admin,tenant_owner,tenant_admin,agent")]
public class UsersController : ControllerBase
{
    private readonly IUserAdminService _service;
    private readonly DeploymentOptions _deployment;

    public UsersController(IUserAdminService service, IOptions<DeploymentOptions> deployment)
    {
        _service = service;
        _deployment = deployment.Value;
    }

    [HttpGet]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin,agent")]
    public async Task<IActionResult> GetList(
        [FromQuery] UserListQuery query,
        [FromServices] IValidator<UserListQuery> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(query, ct);
        if (!validation.IsValid) return ValidationError(validation);
        return Ok(await _service.GetListAsync(query, ct));
    }

    [HttpGet("roles")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin,agent")]
    public async Task<IActionResult> GetRoles(CancellationToken ct)
    {
        var roles = await _service.GetRolesAsync(ct);
        return Ok(_deployment.IsOnPremise
            ? roles.Where(role => !string.Equals(role.Code, "tenant_admin", StringComparison.OrdinalIgnoreCase))
            : roles);
    }

    [HttpGet("{id:int}")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin,agent")]
    public async Task<IActionResult> GetById(int id, CancellationToken ct)
    {
        var result = await _service.GetByIdAsync(id, ct);
        return result is null ? NotFound(new { message = "Пользователь не найден" }) : Ok(result);
    }

    [HttpPost]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public async Task<IActionResult> Create(
        [FromBody] CreateUserRequest request,
        [FromServices] IValidator<CreateUserRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return ValidationError(validation);
        if (await AssignsTenantAdminRole(request.RoleIds, null, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Роль tenant_admin недоступна в On-Premise." });

        return await Run(async () =>
        {
            var created = await _service.CreateAsync(request, ActorId, Ip, ct);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        });
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] UpdateUserRequest request,
        [FromServices] IValidator<UpdateUserRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return ValidationError(validation);
        if (await AssignsTenantAdminRole(request.RoleIds, null, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Роль tenant_admin недоступна в On-Premise." });

        return await Run(async () => Ok(await _service.UpdateAsync(id, request, ActorId, Ip, ct)));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public Task<IActionResult> Delete(int id, CancellationToken ct)
        => Run(async () =>
        {
            await _service.DeleteAsync(id, ActorId, Ip, ct);
            return NoContent();
        });

    [HttpPut("{id:int}/active")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public Task<IActionResult> SetActive(int id, [FromBody] SetUserActiveRequest request, CancellationToken ct)
        => Run(async () => Ok(await _service.SetActiveAsync(id, request.IsActive, ActorId, Ip, ct)));

    [HttpPut("{id:int}/roles")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public async Task<IActionResult> SetRoles(
        int id,
        [FromBody] SetUserRolesRequest request,
        [FromServices] IValidator<SetUserRolesRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return ValidationError(validation);
        if (await AssignsTenantAdminRole(request.RoleIds, request.RoleCodes, ct))
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Роль tenant_admin недоступна в On-Premise." });

        return await Run(async () => Ok(await _service.SetRolesAsync(id, request, ActorId, Ip, ct)));
    }

    [HttpPost("{id:int}/mfa/reset")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public Task<IActionResult> ResetMfa(int id, CancellationToken ct)
        => Run(async () => Ok(await _service.ResetMfaAsync(id, ActorId, Ip, ct)));

    [HttpPost("{id:int}/password/reset")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public Task<IActionResult> ResetPassword(int id, [FromBody] ResetUserPasswordRequest request, CancellationToken ct)
        => Run(async () => Ok(await _service.ResetPasswordAsync(id, request.NewPassword, ActorId, Ip, ct)));

    [HttpPost("{id:int}/unlock")]
    [Authorize(Roles = "admin,tenant_owner,tenant_admin")]
    public Task<IActionResult> Unlock(int id, CancellationToken ct)
        => Run(async () => Ok(await _service.UnlockAsync(id, ActorId, Ip, ct)));

    private int ActorId => int.TryParse(User.FindFirst("Id")?.Value, out var id) ? id : 0;
    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    private async Task<bool> AssignsTenantAdminRole(
        IEnumerable<int>? roleIds,
        IEnumerable<string>? roleCodes,
        CancellationToken ct)
    {
        if (!_deployment.IsOnPremise)
            return false;

        if (roleCodes?.Any(code => string.Equals(code, "tenant_admin", StringComparison.OrdinalIgnoreCase)) == true)
            return true;

        var tenantAdminId = (await _service.GetRolesAsync(ct))
            .FirstOrDefault(role => string.Equals(role.Code, "tenant_admin", StringComparison.OrdinalIgnoreCase))?.Id;
        return tenantAdminId.HasValue && roleIds?.Contains(tenantAdminId.Value) == true;
    }

    private IActionResult ValidationError(FluentValidation.Results.ValidationResult validation)
        => BadRequest(new { message = "Ошибка валидации", errors = validation.ToDictionary() });

    private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (UserAdminException ex)
        {
            var body = new { message = ex.Message };
            return ex.Kind switch
            {
                UserAdminErrorKind.NotFound => NotFound(body),
                UserAdminErrorKind.Conflict => Conflict(body),
                UserAdminErrorKind.Forbidden => StatusCode(StatusCodes.Status403Forbidden, body),
                _ => BadRequest(body)
            };
        }
    }
}
