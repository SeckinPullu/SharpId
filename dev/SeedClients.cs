#:project ../src/Infrastructure/SharpId.Infrastructure/SharpId.Infrastructure.csproj
#:project ../src/Infrastructure/SharpId.Persistence.PostgreSql/SharpId.Persistence.PostgreSql.csproj
#:project ../src/Infrastructure/SharpId.Persistence.SqlServer/SharpId.Persistence.SqlServer.csproj
#:property PublishAot=false

// Local development only: registers the clients the manual test guide uses until the Admin API exists.
// Run with `dotnet run dev/SeedClients.cs`; running it again recreates the clients and drops their tokens.
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SharpId.Application.Options;
using SharpId.Infrastructure.Security;
using SharpId.Persistence.Context;
using static OpenIddict.Abstractions.OpenIddictConstants;

var configuration = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Database:Provider"] = "PostgreSql",
        ["Database:ConnectionString"] = "Host=localhost;Port=5432;Database=sharpid;Username=sharpid;Password=sharpid_dev",
        ["Encryption:MasterSecret"] = "development-only-master-secret-not-for-real-data",
        ["Seed:ServiceSecret"] = "sharpid-service-dev-secret",
    })
    .AddEnvironmentVariables()
    .Build();

var services = new ServiceCollection()
    .AddLogging()
    .AddSingleton<IConfiguration>(configuration);
services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.SectionName));
services.AddOptions<EncryptionOptions>().Bind(configuration.GetSection(EncryptionOptions.SectionName));
services.AddFieldEncryption();
services.AddPersistence();
services.AddOpenIddict().AddCore(core => core.UseSharpIdStores());

await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();

OpenIddictApplicationDescriptor[] clients =
[
    new()
    {
        ClientId = "sharpid-web",
        ClientType = ClientTypes.Public,
        ConsentType = ConsentTypes.Explicit,
        DisplayName = "SharpId Test Web",
        RedirectUris = { new Uri("http://localhost:5555/callback") },
        PostLogoutRedirectUris = { new Uri("http://localhost:5555/signed-out") },
        Permissions =
        {
            Permissions.Endpoints.Authorization,
            Permissions.Endpoints.Token,
            Permissions.Endpoints.EndSession,
            Permissions.GrantTypes.AuthorizationCode,
            Permissions.GrantTypes.RefreshToken,
            Permissions.ResponseTypes.Code,
            Permissions.Scopes.Email,
            Permissions.Scopes.Profile,
            Permissions.Scopes.Phone,
            Permissions.Prefixes.Scope + Scopes.OfflineAccess,
        },
        Requirements = { Requirements.Features.ProofKeyForCodeExchange },
    },
    new()
    {
        ClientId = "sharpid-service",
        ClientSecret = configuration["Seed:ServiceSecret"],
        ClientType = ClientTypes.Confidential,
        DisplayName = "SharpId Test Service",

        // The email permission lets the guide show that client credentials still refuse user scopes.
        Permissions =
        {
            Permissions.Endpoints.Token,
            Permissions.GrantTypes.ClientCredentials,
            Permissions.Scopes.Email,
        },
    },
];

foreach (var client in clients)
{
    if (await manager.FindByClientIdAsync(client.ClientId!) is { } existing)
    {
        await manager.DeleteAsync(existing);
    }

    await manager.CreateAsync(client);
    Console.WriteLine($"Registered {client.ClientId}");
}
