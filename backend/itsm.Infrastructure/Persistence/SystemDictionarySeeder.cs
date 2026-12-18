using itsm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace itsm.Infrastructure.Persistence;

public static class SystemDictionarySeeder
{
    private static readonly (string Code, string Name, string ValueCode, string ValueName)[] Defaults =
    [
        ("warehouses", "Склады", "main", "Основной склад"),
        ("locations", "Места", "head_office", "Головной офис"),
        ("departments", "Подразделения", "it_department", "Департамент IT")
    ];

    public static async Task SeedAllTenantsAsync(ItsmDbContext db, CancellationToken ct = default)
    {
        var tenantIds = await db.Tenants.IgnoreQueryFilters()
            .Select(tenant => tenant.Id)
            .ToListAsync(ct);

        foreach (var tenantId in tenantIds)
            await SeedTenantAsync(db, tenantId, ct);
    }

    public static async Task SeedTenantAsync(ItsmDbContext db, int tenantId, CancellationToken ct = default)
    {
        var dictionaries = await db.Dictionaries.IgnoreQueryFilters()
            .Where(dictionary => dictionary.TenantId == tenantId)
            .ToListAsync(ct);

        foreach (var seed in Defaults)
        {
            var dictionary = dictionaries.FirstOrDefault(item => item.Code == seed.Code);
            if (dictionary is null)
            {
                dictionary = new Dictionary
                {
                    TenantId = tenantId,
                    Code = seed.Code,
                    Name = seed.Name,
                    IsSystem = true,
                    IsArchived = false
                };
                dictionaries.Add(dictionary);
                db.Dictionaries.Add(dictionary);
            }
            else
            {
                dictionary.Name = seed.Name;
                dictionary.IsSystem = true;
                dictionary.IsArchived = false;
            }
        }

        await db.SaveChangesAsync(ct);

        foreach (var seed in Defaults)
        {
            var dictionary = dictionaries.Single(item => item.Code == seed.Code);
            var defaultExists = await db.DictionaryValues.IgnoreQueryFilters()
                .AnyAsync(value => value.DictionaryId == dictionary.Id
                    && (value.Code == seed.ValueCode || value.Name == seed.ValueName), ct);
            if (defaultExists)
                continue;

            db.DictionaryValues.Add(new DictionaryValue
            {
                DictionaryId = dictionary.Id,
                Code = seed.ValueCode,
                Name = seed.ValueName,
                SortOrder = 1,
                IsArchived = false
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
