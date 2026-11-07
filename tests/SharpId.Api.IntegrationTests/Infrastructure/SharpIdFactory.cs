using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Hosts SharpId in memory with test-specific settings on top of required defaults.</summary>
internal sealed class SharpIdFactory(IReadOnlyDictionary<string, string?> settings) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration(configuration => configuration
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Server:Issuer"] = "https://auth.example.com",
                ["Encryption:MasterSecret"] = TestSecrets.MasterSecret,
            })
            .AddInMemoryCollection(settings));
    }
}
