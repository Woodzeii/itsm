using itsm.Domain.Entities;
using itsm.Application.Common.Interfaces;
using itsm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace itsm.WebApi.Controllers;

[ApiController]
[Route("api/knowledge-base")]
[Authorize(Roles = "admin,tenant_owner,manager,agent,engineer")]
public sealed class KnowledgeBaseController(ItsmDbContext db, ITicketAttachmentStorage attachmentStorage) : ControllerBase
{
    private const long MaxFileSizeBytes = 10 * 1024 * 1024;

    [HttpGet]
    [EndpointSummary("Получить список статей базы знаний")]
    public async Task<ActionResult<IReadOnlyList<KnowledgeBaseArticleDto>>> GetAll(
        [FromQuery] string? search,
        [FromQuery] string? category,
        [FromQuery] bool includeArchived = false,
        CancellationToken ct = default)
    {
        var query = db.KnowledgeBaseArticles.AsQueryable();

        if (!includeArchived)
            query = query.Where(article => article.IsPublished == true);

        if (!string.IsNullOrWhiteSpace(category) && category != "Все")
            query = query.Where(article => article.Category == category.Trim());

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

        var seenSystemTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueArticles = articles
            .Where(article =>
            {
                if (!article.IsSystemArticle)
                    return true;

                var title = article.Title.Trim();
                return seenSystemTitles.Add(title);
            })
            .ToList();

        return Ok(uniqueArticles);
    }

    [HttpGet("categories")]
    [EndpointSummary("Получить разделы базы знаний")]
    public async Task<ActionResult<IReadOnlyList<KnowledgeBaseCategoryDto>>> GetCategories(CancellationToken ct)
    {
        var tenantId = db.GetCurrentTenantId();
        var categories = await db.KnowledgeBaseCategories
            .OrderBy(item => item.Name)
            .Select(item => new KnowledgeBaseCategoryDto(item.Id, item.Name, item.Color))
            .ToListAsync(ct);

        var articleCategories = await db.KnowledgeBaseArticles
            .Where(item => item.Category != null && item.Category != "")
            .Select(item => item.Category)
            .Distinct()
            .ToListAsync(ct);

        var names = new HashSet<string>(categories.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var name in articleCategories)
        {
            if (!string.IsNullOrWhiteSpace(name))
                names.Add(name.Trim());
        }

        var result = categories
            .Concat(names
                .Where(name => categories.All(item => !string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                .Select((name, index) => new KnowledgeBaseCategoryDto(-(index + 1), name, GetFallbackCategoryColor(name))))
            .OrderBy(item => item.Name)
            .ToList();

        return Ok(result);
    }

    [HttpPost("categories")]
    [Authorize(Roles = "admin,tenant_owner,engineer")]
    [EndpointSummary("Создать раздел базы знаний")]
    public async Task<ActionResult<KnowledgeBaseCategoryDto>> CreateCategory(
        [FromBody] KnowledgeBaseCategoryRequest request,
        CancellationToken ct)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return BadRequest(new { message = "Название раздела обязательно" });
        if (name.Length > 100)
            return BadRequest(new { message = "Название раздела должно быть не длиннее 100 символов" });

        var tenantId = db.GetCurrentTenantId();
        var exists = await db.KnowledgeBaseCategories
            .AnyAsync(item => item.TenantId == tenantId &&
                              EF.Functions.ILike(item.Name, name), ct);
        if (!exists)
        {
            exists = await db.KnowledgeBaseArticles
                .AnyAsync(item => item.Category != null &&
                                  EF.Functions.ILike(item.Category, name), ct);
        }
        if (exists)
            return Conflict(new { message = "Раздел с таким названием уже существует" });

        var usedColors = await db.KnowledgeBaseCategories
            .Where(item => item.TenantId == tenantId)
            .Select(item => item.Color)
            .ToListAsync(ct);
        var availableColors = CategoryColors
            .Where(color => !usedColors.Contains(color, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        var colorPool = availableColors.Length > 0 ? availableColors : CategoryColors;

        var category = new KnowledgeBaseCategory
        {
            TenantId = tenantId,
            Name = name,
            Color = colorPool[Random.Shared.Next(colorPool.Length)]
        };
        db.KnowledgeBaseCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return Ok(new KnowledgeBaseCategoryDto(category.Id, category.Name, category.Color));
    }

    private static readonly string[] CategoryColors =
    [
        "#2563eb", "#7c3aed", "#db2777", "#ea580c",
        "#16a34a", "#0891b2", "#ca8a04", "#dc2626",
        "#4f46e5", "#0d9488", "#9333ea", "#c026d3"
    ];

    private static string GetFallbackCategoryColor(string name)
    {
        var hash = 17;
        foreach (var character in name)
            hash = unchecked(hash * 31 + char.ToLowerInvariant(character));

        return CategoryColors[(hash & int.MaxValue) % CategoryColors.Length];
    }

    [HttpGet("{id:int}")]
    [EndpointSummary("Получить статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> GetById(int id, CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        return article is null ? NotFound() : Ok(KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpPost("import")]
    [Authorize(Roles = "admin,tenant_owner,engineer")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxFileSizeBytes * 10 + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxFileSizeBytes * 10 + 1024 * 1024)]
    [EndpointSummary("Импортировать файлы как статьи")]
    public async Task<ActionResult<IReadOnlyList<KnowledgeBaseArticleDto>>> Import(
        [FromForm] IFormFile[]? files,
        [FromForm] IFormFile? file,
        [FromForm] string? category,
        [FromForm] int? categoryId,
        CancellationToken ct)
    {
        var selectedFiles = (files is { Length: > 0 } ? files.ToList() : new List<IFormFile>());
        if (file is not null)
            selectedFiles.Add(file);
        if (selectedFiles.Count == 0)
            return BadRequest(new { message = "Не выбраны файлы" });
        if (selectedFiles.Count > 10)
            return BadRequest(new { message = "Можно импортировать не более 10 файлов" });

        var targetCategory = NormalizeCategory(category);
        if (categoryId.HasValue)
        {
            var selectedCategory = await db.KnowledgeBaseCategories
                .FirstOrDefaultAsync(item => item.Id == categoryId.Value, ct);
            if (selectedCategory is null)
                return BadRequest(new { message = "Выбранный раздел не найден" });
            targetCategory = selectedCategory.Name;
        }

        var articles = new List<KnowledgeArticle>();
        foreach (var selectedFile in selectedFiles)
        {
            if (selectedFile.Length <= 0 || selectedFile.Length > MaxFileSizeBytes)
                return BadRequest(new { message = $"Файл {selectedFile.FileName} должен быть меньше или равен 10 МБ" });

            var extension = Path.GetExtension(selectedFile.FileName).ToLowerInvariant();
            if (extension is not ".md" and not ".txt" and not ".docx")
                return BadRequest(new { message = $"Формат {extension} не поддерживается для импорта" });

            await using var stream = selectedFile.OpenReadStream();
            string content;
            if (extension == ".docx")
                content = await ExtractDocxTextAsync(stream, ct);
            else
                content = await ReadTextAsync(stream, ct);

            var title = Path.GetFileNameWithoutExtension(selectedFile.FileName).Trim();
            if (extension == ".md" && TryExtractLeadingMarkdownTitle(content, out var markdownTitle, out var body))
            {
                title = markdownTitle;
                content = body;
            }
            var article = new KnowledgeArticle
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Импортированная статья" : title,
                Content = extension == ".md" ? content : EscapeAndFormatText(content),
                TenantId = db.GetCurrentTenantId(),
                IsSystem = false,
                Category = targetCategory,
                AuthorName = User.FindFirst("Login")?.Value ?? "Администратор",
                IsPublished = true
            };
            if (TryGetUserId(out var creatorId))
                article.CreatedByUserId = creatorId;
            articles.Add(article);
        }
        db.KnowledgeBaseArticles.AddRange(articles);
        await db.SaveChangesAsync(ct);
        return Ok(articles.Select(KnowledgeBaseArticleDto.FromEntity).ToList());
    }

    [HttpPost("{id:int}/attachments")]
    [Authorize(Roles = "admin,tenant_owner,engineer")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxFileSizeBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxFileSizeBytes + 64 * 1024)]
    [EndpointSummary("Прикрепить файл к статье")]
    public async Task<ActionResult<KnowledgeBaseAttachmentDto>> UploadAttachment(
        int id,
        [FromForm] IFormFile? file,
        CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (article is null)
            return NotFound();
        if (file is null)
            return BadRequest(new { message = "Файл не передан" });
        if (file.Length <= 0 || file.Length > MaxFileSizeBytes)
            return BadRequest(new { message = "Размер вложения должен быть от 1 байта до 10 МБ" });

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not ".pdf" and not ".docx" and not ".xlsx")
            return BadRequest(new { message = "Для вложения доступны форматы PDF, DOCX и XLSX" });
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        await using var content = file.OpenReadStream();
        var storageKey = await attachmentStorage.SaveAsync(content, ct);
        try
        {
            var attachment = new KnowledgeBaseArticleAttachment
            {
                ArticleId = article.Id,
                UploadedById = userId,
                FileName = Path.GetFileName(file.FileName),
                StorageKey = storageKey,
                ContentType = string.IsNullOrWhiteSpace(file.ContentType)
                    ? "application/octet-stream"
                    : file.ContentType,
                SizeBytes = file.Length
            };
            db.KnowledgeBaseArticleAttachments.Add(attachment);
            await db.SaveChangesAsync(ct);
            return Ok(KnowledgeBaseAttachmentDto.FromEntity(attachment));
        }
        catch
        {
            await attachmentStorage.DeleteAsync(storageKey, ct);
            throw;
        }
    }

    [HttpGet("{id:int}/attachments")]
    [EndpointSummary("Получить вложения статьи")]
    public async Task<ActionResult<IReadOnlyList<KnowledgeBaseAttachmentDto>>> GetAttachments(int id, CancellationToken ct)
    {
        var exists = await db.KnowledgeBaseArticles.AnyAsync(article => article.Id == id, ct);
        if (!exists)
            return NotFound();

        var attachments = await db.KnowledgeBaseArticleAttachments
            .Where(item => item.ArticleId == id)
            .OrderByDescending(item => item.UploadedAt)
            .Select(item => KnowledgeBaseAttachmentDto.FromEntity(item))
            .ToListAsync(ct);
        return Ok(attachments);
    }

    [HttpGet("{id:int}/attachments/{attachmentId:guid}")]
    [EndpointSummary("Скачать вложение статьи")]
    public async Task<IActionResult> DownloadAttachment(int id, Guid attachmentId, CancellationToken ct)
    {
        var attachment = await db.KnowledgeBaseArticleAttachments
            .FirstOrDefaultAsync(item => item.ArticleId == id && item.Id == attachmentId, ct);
        if (attachment is null)
            return NotFound();

        var stream = await attachmentStorage.OpenReadAsync(attachment.StorageKey, ct);
        if (stream is null)
            return NotFound();
        return File(stream, attachment.ContentType, attachment.FileName);
    }

    [HttpDelete("{id:int}/attachments/{attachmentId:guid}")]
    [Authorize(Roles = "admin,tenant_owner,engineer")]
    [EndpointSummary("Удалить вложение статьи")]
    public async Task<IActionResult> DeleteAttachment(int id, Guid attachmentId, CancellationToken ct)
    {
        var attachment = await db.KnowledgeBaseArticleAttachments
            .FirstOrDefaultAsync(item => item.ArticleId == id && item.Id == attachmentId, ct);
        if (attachment is null)
            return NotFound();

        await attachmentStorage.DeleteAsync(attachment.StorageKey, ct);
        db.KnowledgeBaseArticleAttachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost]
    [Authorize(Roles = "admin,tenant_owner,engineer")]
    [EndpointSummary("Создать статью базы знаний")]
    public async Task<ActionResult<KnowledgeBaseArticleDto>> Create(
        [FromBody] KnowledgeBaseArticleRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return BadRequest(new { message = "Название статьи обязательно" });
        if (request.IsSystemArticle && !User.IsInRole("admin"))
            return Forbid();

        var article = new KnowledgeArticle
        {
            Title = request.Title.Trim(),
            Content = request.Content ?? string.Empty,
            ServiceId = request.ServiceId,
            IsPublished = request.IsPublished,
            TenantId = request.IsSystemArticle ? 0 : db.GetCurrentTenantId(),
            IsSystem = request.IsSystemArticle,
            Category = NormalizeCategory(request.Category),
            AuthorName = request.IsSystemArticle ? "Система" : (User.FindFirst("Login")?.Value ?? "Администратор")
        };
        if (TryGetUserId(out var creatorId))
            article.CreatedByUserId = creatorId;

        db.KnowledgeBaseArticles.Add(article);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetById), new { id = article.Id }, KnowledgeBaseArticleDto.FromEntity(article));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "admin,tenant_owner,engineer")]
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
    [Authorize(Roles = "admin,tenant_owner,engineer")]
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
    [Authorize(Roles = "admin,tenant_owner,engineer")]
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
    [Authorize(Roles = "admin,tenant_owner,engineer")]
    [EndpointSummary("Удалить статью базы знаний")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var article = await db.KnowledgeBaseArticles.FirstOrDefaultAsync(item => item.Id == id, ct);
        if (article is null)
            return NotFound();
        if (article.IsSystem)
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

    private bool TryGetUserId(out int userId)
    {
        userId = 0;
        var value = User.FindFirst("Id")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(value, out userId) && userId > 0;
    }

    private static async Task<string> ReadTextAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(ct);
    }

    private static async Task<string> ExtractDocxTextAsync(Stream stream, CancellationToken ct)
    {
        await using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        copy.Position = 0;

        using var archive = new ZipArchive(copy, ZipArchiveMode.Read, leaveOpen: false);
        var document = archive.GetEntry("word/document.xml");
        if (document is null)
            throw new InvalidOperationException("Файл DOCX не содержит текст документа.");

        await using var documentStream = document.Open();
        var xml = await ReadTextAsync(documentStream, ct);
        var text = Regex.Replace(xml, @"</w:p>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<w:tab[^>]*/>", "\t", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", string.Empty);

        return System.Net.WebUtility.HtmlDecode(text)
            .Replace("\r\n", "\n")
            .Trim();
    }

    private static string EscapeAndFormatText(string text)
    {
        var escaped = text
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
        return $"<pre>{escaped}</pre>";
    }

    private static bool TryExtractLeadingMarkdownTitle(
        string content,
        out string title,
        out string body)
    {
        title = string.Empty;
        body = content;

        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim().TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(line))
                continue;

            if (!line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("##", StringComparison.Ordinal))
                return false;

            title = line.Substring(2).Trim();
            if (string.IsNullOrWhiteSpace(title))
                return false;

            body = string.Join("\n", lines.Skip(i + 1)).TrimStart('\n', '\r');
            return true;
        }

        return false;
    }
}

public sealed record KnowledgeBaseArticleRequest(
    string Title,
    string? Content,
    int? ServiceId,
    bool? IsPublished,
    string? Category,
    bool IsSystemArticle = false);

public sealed record KnowledgeBaseCategoryRequest(string? Name);

public sealed record KnowledgeBaseCategoryDto(int Id, string Name, string Color);

public sealed record KnowledgeBaseArticleDto(
    int Id,
    string Title,
    string Content,
    int? ServiceId,
    int TenantId,
    bool IsSystemArticle,
    bool IsSystem,
    string Category,
    string AuthorName,
    int? CreatedByUserId,
    bool? IsPublished,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static KnowledgeBaseArticleDto FromEntity(KnowledgeArticle article) => new(
        article.Id,
        article.Title,
        article.Content,
        article.ServiceId,
        article.TenantId,
        article.IsSystem,
        article.IsSystem,
        article.Category,
        article.AuthorName,
        article.CreatedByUserId,
        article.IsPublished,
        article.CreatedAt,
        article.UpdatedAt);
}

public sealed record KnowledgeBaseImportDraft(
    string Title,
    string Content,
    string Category,
    string FileName);

public sealed record KnowledgeBaseAttachmentDto(
    Guid Id,
    int ArticleId,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset UploadedAt)
{
    public static KnowledgeBaseAttachmentDto FromEntity(KnowledgeBaseArticleAttachment attachment) => new(
        attachment.Id,
        attachment.ArticleId,
        attachment.FileName,
        attachment.ContentType,
        attachment.SizeBytes,
        attachment.UploadedAt);
}
