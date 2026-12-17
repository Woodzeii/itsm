namespace itsm.Domain.Entities;

public class KnowledgeBaseArticle : IMultiTenant
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int? ServiceId { get; set; }
    public int TenantId { get; set; }
    public bool IsSystemArticle { get; set; }
    public string Category { get; set; } = "Инструкции по системе";
    public string AuthorName { get; set; } = "Система";
    public bool? IsPublished { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ServiceCatalog? Service { get; set; }
}