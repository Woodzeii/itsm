using System.Security.Claims;
using FluentValidation;
using itsm.Application.Common.Interfaces;
using itsm.Application.Common.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/asset-classes")]
[Authorize(Roles = "admin,tenant_owner,agent")]
public class AssetClassesController : ControllerBase
{
    private readonly IAssetClassService _service;

    public AssetClassesController(IAssetClassService service)
    {
        _service = service;
    }

    // ==================== AssetClass ====================

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => Ok(await _service.GetAllAsync(ct));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id, CancellationToken ct)
    {
        var result = await _service.GetByIdAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> Create(
        [FromBody] CreateAssetClassRequest request,
        [FromServices] IValidator<CreateAssetClassRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return BadRequest(new { message = "Ошибка валидации", errors = validation.ToDictionary() });
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        try
        {
            var created = await _service.CreateAsync(request, ct, actorId);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> Update(
        int id,
        [FromBody] UpdateAssetClassRequest request,
        [FromServices] IValidator<UpdateAssetClassRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return BadRequest(new { message = "Ошибка валидации", errors = validation.ToDictionary() });
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var updated = await _service.UpdateAsync(id, request, ct, actorId);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        try
        {
            var deleted = await _service.DeleteAsync(id, ct, actorId);
            return deleted ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/deactivate")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> Deactivate(int id, CancellationToken ct)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var result = await _service.DeactivateAsync(id, ct, actorId);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id:int}/activate")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> Activate(int id, CancellationToken ct)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var result = await _service.ActivateAsync(id, ct, actorId);
        return result is null ? NotFound() : Ok(result);
    }

    // ==================== AssetClassAttribute ====================

    [HttpGet("{id:int}/attributes")]
    public async Task<IActionResult> GetAttributes(int id, CancellationToken ct)
        => Ok(await _service.GetAttributesAsync(id, ct));

    [HttpGet("{id:int}/attributes/{attributeId:int}")]
    public async Task<IActionResult> GetAttribute(int id, int attributeId, CancellationToken ct)
    {
        var result = await _service.GetAttributeAsync(id, attributeId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id:int}/attributes")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> CreateAttribute(
        int id,
        [FromBody] CreateAssetClassAttributeRequest request,
        [FromServices] IValidator<CreateAssetClassAttributeRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return BadRequest(new { message = "Ошибка валидации", errors = validation.ToDictionary() });
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        try
        {
            var created = await _service.CreateAttributeAsync(id, request, ct, actorId);
            if (created is null) return NotFound();

            return CreatedAtAction(nameof(GetAttribute),
                new { id, attributeId = created.Id }, created);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPut("{id:int}/attributes/{attributeId:int}")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> UpdateAttribute(
        int id,
        int attributeId,
        [FromBody] UpdateAssetClassAttributeRequest request,
        [FromServices] IValidator<UpdateAssetClassAttributeRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return BadRequest(new { message = "Ошибка валидации", errors = validation.ToDictionary() });
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var updated = await _service.UpdateAttributeAsync(id, attributeId, request, ct, actorId);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("{id:int}/attributes/{attributeId:int}")]
    [Authorize(Roles = "admin,tenant_owner")]
    public async Task<IActionResult> DeleteAttribute(int id, int attributeId, CancellationToken ct)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var deleted = await _service.DeleteAttributeAsync(id, attributeId, ct, actorId);
        return deleted ? NoContent() : NotFound();
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue("Id") ?? User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}