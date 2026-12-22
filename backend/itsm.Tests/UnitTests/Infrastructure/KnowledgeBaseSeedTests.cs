using itsm.Application.Common.Interfaces;
using itsm.Domain.Entities;
using itsm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace itsm.Tests.UnitTests.Infrastructure;

public class KnowledgeBaseSeedTests
{
    [Fact]
    public async Task SeedPublishesGuidesOnceAndPreservesLocalEditsAndVisibility()
    {
        var options = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var tenant = new TenantContext();
        tenant.SetCurrentTenantId(1);
        await using var db = new ItsmDbContext(options, tenant);
        await db.Database.EnsureCreatedAsync();
        var seeder = new DatabaseSeeder(db, Mock.Of<IPasswordHasher>(), NullLogger<DatabaseSeeder>.Instance);
        const string title = "Как создать заявку на портале и получить её номер";
        var local = new KnowledgeArticle { Title = title, TenantId = 1, Content = "Регламент отдела" };
        db.KnowledgeBaseArticles.Add(local);
        await db.SaveChangesAsync();

        await seeder.SeedKnowledgeBaseAsync();
        var guides = await db.KnowledgeBaseArticles.Where(a => a.IsSystem).ToListAsync();
        Assert.True(guides.Count >= 64);
        Assert.Equal(guides.Count, guides.Select(a => a.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(9, guides.Select(a => a.Category).Distinct().Count());
        Assert.All(guides, a =>
        {
            Assert.True(a.IsPublished);
            Assert.Equal(0, a.TenantId);
            Assert.True(a.Content.Length > 200);
            Assert.False(string.IsNullOrWhiteSpace(a.Title));
        });
        var edited = guides.Single(a => a.Title == title);
        edited.Content = "Исправлено вручную";
        edited.IsPublished = false;
        var categories = await db.KnowledgeBaseCategories.CountAsync();
        var originalDates = guides.ToDictionary(a => a.Id, a => a.UpdatedAt);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await seeder.SeedKnowledgeBaseAsync();
        var saved = await db.KnowledgeBaseArticles.ToListAsync();
        Assert.Equal(guides.Count + 1, saved.Count);
        Assert.Equal(categories, await db.KnowledgeBaseCategories.CountAsync());
        Assert.Equal("Регламент отдела", saved.Single(a => a.Id == local.Id).Content);
        Assert.Equal("Исправлено вручную", saved.Single(a => a.Id == edited.Id).Content);
        Assert.False(saved.Single(a => a.Id == edited.Id).IsPublished);
        Assert.All(saved.Where(a => a.IsSystem), a => Assert.Equal(originalDates[a.Id], a.UpdatedAt));
    }
}
