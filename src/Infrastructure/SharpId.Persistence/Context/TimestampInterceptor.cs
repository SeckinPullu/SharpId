using Microsoft.EntityFrameworkCore;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Context;

/// <summary>Stamps <see cref="ITimestamped"/> entities, so Domain methods never need the clock.</summary>
internal sealed class TimestampInterceptor(TimeProvider timeProvider) : BeforeSaveInterceptor
{
    protected override void BeforeSave(DbContext context)
    {
        var now = timeProvider.GetUtcNow();
        var reencrypted = (context as SharpIdDbContext)?.ReencryptionMarks;

        foreach (var entry in context.ChangeTracker.Entries<ITimestamped>())
        {
            // Re-encryption rewrites stored values without changing them, so the record was not updated.
            if (reencrypted?.IsMarked(entry.Entity) == true)
            {
                continue;
            }

            if (entry.State == EntityState.Added)
            {
                entry.Property(nameof(ITimestamped.CreatedAt)).CurrentValue = now;
                entry.Property(nameof(ITimestamped.UpdatedAt)).CurrentValue = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(nameof(ITimestamped.UpdatedAt)).CurrentValue = now;
            }
        }

        // Marks cover one save, so a later write in the same context is stamped as usual.
        reencrypted?.Clear();
    }
}
