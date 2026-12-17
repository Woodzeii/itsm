using System.ComponentModel.DataAnnotations.Schema;

namespace itsm.Domain.Entities;

public class KnowledgeArticle : IMultiTenant
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int? ServiceId { get; set; }
    public int TenantId { get; set; }
    public bool IsSystem { get; set; }
    [NotMapped]
    public bool IsSystemArticle
    {
        get => IsSystem;
        set => IsSystem = value;
    }
    public int? CreatedByUserId { get; set; }
    public string Category { get; set; } = "Инструкции по системе";
    public string AuthorName { get; set; } = "Система";
    public bool? IsPublished { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ServiceCatalog? Service { get; set; }
    public User? CreatedBy { get; set; }
    public ICollection<KnowledgeBaseArticleAttachment> Attachments { get; set; } = new List<KnowledgeBaseArticleAttachment>();
}