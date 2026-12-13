using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Hosts SharpId in memory with test-specific settings on top of required defaults.</summary>
internal sealed class SharpIdFactory(
    IReadOnlyDictionary<string, string?> settings,
    Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<Program>
{
    /// <summary>A browser-like client: HTTPS so secure cookies flow, and redirects left for the test to inspect.</summary>
    public HttpClient CreateBrowser() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost"),
        });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration(configuration => configuration
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Server:Issuer"] = "https://auth.example.com",
                ["Encryption:MasterSecret"] = TestSecrets.MasterSecret,

                // In-memory requests all share one address, so tests would trip the limits; rate limit tests turn them on.
                ["RateLimiting:Enabled"] = "false",
            })
            .AddInMemoryCollection(settings));

        builder.ConfigureTestServices(StrictStringLocalizerFactory.Register);

        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }
}
