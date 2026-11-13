using Microsoft.EntityFrameworkCore;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Context;

/// <summary>Stamps <see cref="ITimestamped"/> entities, so Domain methods never need the clock.</summary>
internal sealed class TimestampInterceptor(TimeProvider timeProvider) : BeforeSaveInterceptor
{
    protected override void BeforeSave(DbContext context)
    {
        var now = timeProvider.GetUtcNow();

        foreach (var entry in context.ChangeTracker.Entries<ITimestamped>())
        {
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
    }
}
