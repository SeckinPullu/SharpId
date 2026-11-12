using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Persistence.Encryption;

/// <summary>Recomputes blind indexes of added and changed values, so no caller can forget one.</summary>
internal sealed class BlindIndexInterceptor(IBlindIndexer indexer) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Update(eventData.Context);

        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Update(eventData.Context);

        return ValueTask.FromResult(result);
    }

    private void Update(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries().Where(entry => entry.State is EntityState.Added or EntityState.Modified))
        {
            foreach (var source in entry.Metadata.GetProperties().Where(BlindIndexExtensions.HasBlindIndex))
            {
                var sourceEntry = entry.Property(source.Name);

                if (entry.State == EntityState.Modified && !sourceEntry.IsModified)
                {
                    continue;
                }

                entry.Property(BlindIndexExtensions.IndexPropertyName(source)).CurrentValue =
                    sourceEntry.CurrentValue is string value ? BlindIndexExtensions.Compute(indexer, source, value) : null;
            }
        }
    }
}
