using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpId.Persistence.Repositories;

namespace SharpId.Persistence.Context;

/// <summary>Points OpenIddict and Data Protection at SharpId's database.</summary>
public static class OpenIdConnectStorage
{
    /// <summary>Uses OpenIddict's EF Core stores (ADR-0001) on <see cref="SharpIdDbContext"/> with Guid keys.</summary>
    public static OpenIddictCoreBuilder UseSharpIdStores(this OpenIddictCoreBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEntityFrameworkCore().UseDbContext<SharpIdDbContext>().ReplaceDefaultEntities<Guid>();

        return builder;
    }

    public static IDataProtectionBuilder PersistKeysToSharpIdDatabase(this IDataProtectionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(provider =>
            new ConfigureOptions<KeyManagementOptions>(options =>
                options.XmlRepository = new DataProtectionKeyRepository(provider.GetRequiredService<IServiceScopeFactory>())));

        return builder;
    }
}
