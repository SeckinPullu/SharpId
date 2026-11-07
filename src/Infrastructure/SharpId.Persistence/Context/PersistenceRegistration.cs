using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
        services.AddDbContext<SharpIdDbContext>((provider, builder) =>
            UseConfiguredProvider(builder, provider.GetRequiredService<IOptions<DatabaseOptions>>().Value)
                .UseFieldEncryption());

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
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
