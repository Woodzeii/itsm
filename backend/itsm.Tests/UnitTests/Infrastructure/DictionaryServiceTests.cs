using FluentAssertions;
using itsm.Infrastructure.Persistence;
using itsm.Infrastructure.Persistence.Services;
using Microsoft.EntityFrameworkCore;

namespace itsm.Tests.UnitTests.Infrastructure;

public class DictionaryServiceTests
{
    [Theory]
    [InlineData("warehouses")]
    [InlineData("locations")]
    [InlineData("departments")]
    public async Task SystemDictionaries_CannotBeDeletedOrArchived(string code)
    {
        var options = new DbContextOptionsBuilder<ItsmDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var tenantContext = new TenantContext();
        tenantContext.SetCurrentTenantId(1);
        await using var db = new ItsmDbContext(options, tenantContext);
        await db.Database.EnsureCreatedAsync();
        await SystemDictionarySeeder.SeedTenantAsync(db, 1);
        var service = new DictionaryService(db);

        var delete = () => service.DeleteAsync(code);
        await delete.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Системный справочник нельзя удалить*");

        var archive = () => service.ArchiveAsync(code);
        await archive.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Системный справочник нельзя архивировать*");
    }
}
