using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Security;

public static class SecurityRegistration
{
    public static IServiceCollection AddFieldEncryption(this IServiceCollection services)
    {
        services.AddSingleton(provider =>
            EncryptionKey.Derive(provider.GetRequiredService<IOptions<EncryptionOptions>>().Value.MasterSecret!));
        services.AddSingleton<IFieldEncryptor, AesGcmFieldEncryptor>();
        services.AddSingleton<IBlindIndexer, HmacBlindIndexer>();

        return services;
    }
}
