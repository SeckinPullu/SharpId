using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Repositories;

/// <summary>Stores Data Protection keys in the database, so every replica reads and writes one key ring.</summary>
internal sealed class DataProtectionKeyRepository(IServiceScopeFactory scopeFactory) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SharpIdDbContext>();

        return dbContext.Set<DataProtectionKey>()
            .AsNoTracking()
            .OrderBy(key => key.Id)
            .AsEnumerable()
            .Select(key => XElement.Parse(key.Xml))
            .ToList()
            .AsReadOnly();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);

        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SharpIdDbContext>();

        dbContext.Add(DataProtectionKey.Create(friendlyName, element.ToString(SaveOptions.DisableFormatting)));

        // IXmlRepository is synchronous, and Data Protection calls it rarely, outside any request.
        scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync().GetAwaiter().GetResult();
    }
}
