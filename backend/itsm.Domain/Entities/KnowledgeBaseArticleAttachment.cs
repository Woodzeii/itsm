namespace itsm.Domain.Entities;

public class KnowledgeBaseArticleAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int ArticleId { get; set; }
    public int UploadedById { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StorageKey { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;

    public KnowledgeBaseArticle Article { get; set; } = null!;
    public User UploadedBy { get; set; } = null!;
}
