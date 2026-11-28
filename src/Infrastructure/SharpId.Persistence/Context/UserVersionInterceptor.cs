using Microsoft.EntityFrameworkCore;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Context;

/// <summary>Renews the version of every user whose row a save updates, so no Domain method can forget it.</summary>
internal sealed class UserVersionInterceptor : BeforeSaveInterceptor
{
    protected override void BeforeSave(DbContext context)
    {
        // Token and role changes touch other tables and leave the user Unchanged, so they never conflict with a sign-in.
        foreach (var entry in context.ChangeTracker.Entries<User>().Where(entry => entry.State == EntityState.Modified))
        {
            entry.Property(user => user.Version).CurrentValue = Guid.NewGuid();
        }
    }
}
