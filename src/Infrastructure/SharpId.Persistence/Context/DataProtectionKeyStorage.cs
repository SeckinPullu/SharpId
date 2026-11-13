using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpId.Persistence.Repositories;

namespace SharpId.Persistence.Context;

/// <summary>Points Data Protection at SharpId's database.</summary>
public static class DataProtectionKeyStorage
{
    public static IDataProtectionBuilder PersistKeysToSharpIdDatabase(this IDataProtectionBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(provider =>
            new ConfigureOptions<KeyManagementOptions>(options =>
                options.XmlRepository = new DataProtectionKeyRepository(provider.GetRequiredService<IServiceScopeFactory>())));

        return builder;
    }
}
