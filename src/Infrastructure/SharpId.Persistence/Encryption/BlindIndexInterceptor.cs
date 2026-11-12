using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Security;
using SharpId.Persistence.Context;

namespace SharpId.Persistence.Encryption;

/// <summary>Recomputes blind indexes of added and changed values, so no caller can forget one.</summary>
internal sealed class BlindIndexInterceptor(IBlindIndexer indexer) : BeforeSaveInterceptor
{
    protected override void BeforeSave(DbContext context) => RecomputeBlindIndexes(context);

    private void RecomputeBlindIndexes(DbContext context)
    {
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
