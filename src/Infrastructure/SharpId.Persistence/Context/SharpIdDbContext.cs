using Microsoft.EntityFrameworkCore;

namespace SharpId.Persistence.Context;

public sealed class SharpIdDbContext(DbContextOptions<SharpIdDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SharpIdDbContext).Assembly);
}
