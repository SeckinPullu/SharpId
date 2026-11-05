using System.Diagnostics;

namespace SharpId.Api.IntegrationTests;

/// <summary>Runs the real process, since a bad configuration must end it with a clear error.</summary>
public sealed class StartupFailureTests
{
    private const string ValidIssuer = "https://auth.example.com";
    private const string ValidConnectionString = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=never-log-this;Timeout=1";

    [Fact]
    public Task Missing_provider_stops_startup() =>
        AssertStartupFailsAsync(("Database__ConnectionString", ValidConnectionString), ("Server__Issuer", ValidIssuer), expected: "Provider");

    [Fact]
    public Task Missing_connection_string_stops_startup() =>
        AssertStartupFailsAsync(("Database__Provider", "PostgreSql"), ("Server__Issuer", ValidIssuer), expected: "ConnectionString");

    [Fact]
    public Task Unknown_provider_stops_startup() =>
        AssertStartupFailsAsync(("Database__Provider", "Oracle"), ("Database__ConnectionString", ValidConnectionString), ("Server__Issuer", ValidIssuer), expected: "Oracle");

    [Fact]
    public Task Missing_issuer_stops_startup() =>
        AssertStartupFailsAsync(("Database__Provider", "PostgreSql"), ("Database__ConnectionString", ValidConnectionString), expected: "Issuer");

    [Fact]
    public Task Unreachable_database_stops_startup_while_auto_migration_is_on() =>
        AssertStartupFailsAsync(("Database__Provider", "PostgreSql"), ("Database__ConnectionString", ValidConnectionString), ("Server__Issuer", ValidIssuer), expected: "SharpId stopped");

    private static Task AssertStartupFailsAsync((string Key, string Value) a, (string Key, string Value) b, string expected) =>
        AssertStartupFailsAsync([a, b], expected);

    private static Task AssertStartupFailsAsync((string Key, string Value) a, (string Key, string Value) b, (string Key, string Value) c, string expected) =>
        AssertStartupFailsAsync([a, b, c], expected);

    private static async Task AssertStartupFailsAsync((string Key, string Value)[] settings, string expected)
    {
        var apiPath = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo("dotnet", [apiPath])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(apiPath),
        };
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";

        foreach (var (key, value) in settings)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);

        await process.WaitForExitAsync(timeout.Token);
        var combined = await output + await errors;

        Assert.Equal(1, process.ExitCode);
        Assert.Contains(expected, combined);
        Assert.DoesNotContain("never-log-this", combined);
    }
}
