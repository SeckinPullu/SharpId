using Microsoft.Extensions.DependencyInjection;

namespace SharpId.Persistence.Context;

/// <summary>Points OpenIddict at SharpId's database.</summary>
public static class OpenIddictStores
{
    /// <summary>Uses OpenIddict's EF Core stores (ADR-0001) on <see cref="SharpIdDbContext"/> with Guid keys.</summary>
    public static OpenIddictCoreBuilder UseSharpIdStores(this OpenIddictCoreBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEntityFrameworkCore().UseDbContext<SharpIdDbContext>().ReplaceDefaultEntities<Guid>();

        return builder;
    }
}
