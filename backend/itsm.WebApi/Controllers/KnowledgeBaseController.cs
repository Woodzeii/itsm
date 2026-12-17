using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/knowledge-base")]
[Authorize(Roles = "admin,tenant_owner,manager,agent,engineer")]
public sealed class KnowledgeBaseController(ItsmDbContext db) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Получить список статей базы знаний")]
    public async Task<ActionResult<IReadOnlyList<KnowledgeBaseArticleDto>>> GetAll(
        [FromQuery] string? search,
        [FromQuery] bool includeArchived = false,
        CancellationToken ct = default)
    {
        var query = db.KnowledgeBaseArticles.AsQueryable();

        if (!includeArchived)
            query = query.Where(article => article.IsPublished == true);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(article =>
                EF.Functions.ILike(article.Title, $"%{term}%") ||
                EF.Functions.ILike(article.Content, $"%{term}%"));
        }

        var articles = await query
            .OrderByDescending(article => article.UpdatedAt)
            .Select(article => KnowledgeBaseArticleDto.FromEntity(article))
            .ToListAsync(ct);

        return Ok(articles);
    }

    [HttpGet("{id:int}")]
    [EndpointSummary("Получить статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> GetById(int id, CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        return article is null ? NotFound() : Ok(KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpPost]
    [Authorize(Roles = "admin")]
    [EndpointSummary("Создать статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> Create(
        [FromBody] KnowledgeBaseArticleRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return BadRequest(new { message = "Название статьи обязательно" });

        var article = new KnowledgeBaseArticle
        {
            Title = request.Title.Trim(),
            Content = request.Content ?? string.Empty,
            ServiceId = request.ServiceId,
            IsPublished = request.IsPublished,
            TenantId = request.IsSystemArticle ? 0 : db.GetCurrentTenantId(),
            IsSystemArticle = request.IsSystemArticle,
            Category = NormalizeCategory(request.Category),
            AuthorName = request.IsSystemArticle ? "Система" : (User.FindFirst("Login")?.Value ?? "Администратор")
        };

        db.KnowledgeBaseArticles.Add(article);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetById), new { id = article.Id }, KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "admin")]
    [EndpointSummary("Изменить статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> Update(
        int id,
        [FromBody] KnowledgeBaseArticleRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return BadRequest(new { message = "Название статьи обязательно" });

        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (article is null)
            return NotFound();
        if (article.IsSystemArticle && !User.IsInRole("admin"))
            return Forbid();

        article.Title = request.Title.Trim();
        article.Content = request.Content ?? string.Empty;
        article.ServiceId = request.ServiceId;
        article.IsPublished = request.IsPublished;
        article.Category = NormalizeCategory(request.Category);
        article.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        return Ok(KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpPost("{id:int}/archive")]
    [Authorize(Roles = "admin")]
    [EndpointSummary("Архивировать статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> Archive(int id, CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (article is null)
            return NotFound();

        article.IsPublished = false;
        article.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = "admin")]
    [EndpointSummary("Восстановить статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> Restore(int id, CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (article is null)
            return NotFound();

        article.IsPublished = true;
        article.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "admin")]
    [EndpointSummary("Удалить статью базы знаний")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (article is null)
            return NotFound();
        if (article.IsSystemArticle)
            return Conflict(new { message = "Встроенную статью нельзя удалить. Её можно скрыть." });

        db.KnowledgeBaseArticles.Remove(article);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static string NormalizeCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
            return "Инструкции по системе";
        return category.Trim();
    }
}

public sealed record KnowledgeBaseArticleRequest(
    string Title,
    string? Content,
    int? ServiceId,
    bool? IsPublished,
    string? Category,
    bool IsSystemArticle = false);

public sealed record KnowledgeBaseArticleDto(
    int Id,
    string Title,
    string Content,
    int? ServiceId,
    int TenantId,
    bool IsSystemArticle,
    string Category,
    string AuthorName,
    bool? IsPublished,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static KnowledgeBaseArticleDto FromEntity(KnowledgeBaseArticle article) => new(
        article.Id,
        article.Title,
        article.Content,
        article.ServiceId,
        article.TenantId,
        article.IsSystemArticle,
        article.Category,
        article.AuthorName,
        article.IsPublished,
        article.CreatedAt,
        article.UpdatedAt);
}
