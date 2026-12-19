using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;
using SharpId.Persistence.Encryption;
using SharpId.Persistence.Repositories;
using SharpId.Persistence.Validation;

namespace SharpId.Persistence.Context;

public static class PersistenceRegistration
{
    private const string PostgreSqlMigrations = "SharpId.Persistence.PostgreSql";
    private const string SqlServerMigrations = "SharpId.Persistence.SqlServer";

    public static IServiceCollection AddPersistence(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<DatabaseOptions>, ConnectionStringValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<BlindIndexInterceptor>();
        services.AddSingleton<TimestampInterceptor>();
        services.AddSingleton<UserVersionInterceptor>();
        services.AddDbContext<SharpIdDbContext>((provider, builder) =>
            UseConfiguredProvider(builder, provider.GetRequiredService<IOptions<DatabaseOptions>>().Value)
                .UseFieldEncryption()
                .AddInterceptors(
                    provider.GetRequiredService<BlindIndexInterceptor>(),
                    provider.GetRequiredService<TimestampInterceptor>(),
                    provider.GetRequiredService<UserVersionInterceptor>()));

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IUserTokenRepository, UserTokenRepository>();
        services.AddScoped<IServerKeyRepository, ServerKeyRepository>();
        services.AddScoped<ILogEntryRepository, LogEntryRepository>();
        services.AddScoped<ISecretRotationRepository, SecretRotationRepository>();
        services.AddScoped<IEncryptedDataRepository, EncryptedDataRepository>();
        services.AddHostedService<DatabaseMigrationService>();

        return services;
    }

    public static IHealthChecksBuilder AddDatabaseCheck(this IHealthChecksBuilder builder, params string[] tags) =>
        builder.AddCheck<DatabaseReadyHealthCheck>("database", tags: tags);

    private static DbContextOptionsBuilder UseConfiguredProvider(DbContextOptionsBuilder builder, DatabaseOptions options)
    {
        switch (options.Provider)
        {
            case DatabaseProvider.PostgreSql:
                builder.UseNpgsql(options.ConnectionString, npgsql => npgsql.MigrationsAssembly(PostgreSqlMigrations));
                break;
            case DatabaseProvider.SqlServer:
                builder.UseSqlServer(options.ConnectionString, sql => sql.MigrationsAssembly(SqlServerMigrations));
                break;
            default:
                throw new InvalidOperationException($"Unsupported database provider '{options.Provider}'.");
        }

        return builder;
    }
}
