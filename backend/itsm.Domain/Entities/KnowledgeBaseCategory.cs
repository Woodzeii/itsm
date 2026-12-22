using System.ComponentModel.DataAnnotations;

namespace itsm.Domain.Entities;

public class KnowledgeBaseCategory : IMultiTenant
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;
    [MaxLength(7)]
    public string Color { get; set; } = "#64748b";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
