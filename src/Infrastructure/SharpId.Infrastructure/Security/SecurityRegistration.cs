using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Security;

public static class SecurityRegistration
{
    public static IServiceCollection AddFieldEncryption(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<EncryptionOptions>, KeyIdCollisionValidator>();
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<EncryptionOptions>>().Value;

            return DerivedKeys.From(options.MasterSecret!, options.PreviousSecrets);
        });
        services.AddSingleton<IFieldEncryptor, AesGcmFieldEncryptor>();
        services.AddSingleton<SecretRotationGuard>();
        services.AddSingleton<IBlindIndexer, HmacBlindIndexer>();

        return services;
    }

    public static IServiceCollection AddUserTokens(this IServiceCollection services) =>
        services.AddSingleton<IUserTokenGenerator, UserTokenGenerator>();

    public static IServiceCollection AddMfa(this IServiceCollection services) =>
        services
            .AddSingleton<ITotpService, TotpService>()
            .AddSingleton<IQrCodeRenderer, QrCodeRenderer>();

    public static IServiceCollection AddPasswordHashing(this IServiceCollection services) =>
        services
            .AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>()
            .AddHostedService<PasswordHasherWarmup>();
}
