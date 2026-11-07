using SharpId.Api.IntegrationTests.Infrastructure;

namespace SharpId.Api.IntegrationTests;

/// <summary>Runs the real process, since a bad configuration must end it with a clear error.</summary>
public sealed class StartupFailureTests
{
    private const string Urls = "http://127.0.0.1:0";
    private const string Secret = "never-log-this";
    private const string ProviderRequired = "The Provider field is required.";
    private const string ConnectionStringRequired = "The ConnectionString field is required.";
    private const string IssuerRequired = "The Issuer field is required.";
    private const string MasterSecretRequired = "The MasterSecret field is required.";

    private static readonly (string, string) Issuer = ("Server__Issuer", "https://auth.example.com");
    private static readonly (string, string) PostgreSql = ("Database__Provider", "PostgreSql");
    private static readonly (string, string) SqlServer = ("Database__Provider", "SqlServer");
    private static readonly (string, string) Connection = ("Database__ConnectionString", ApiProcess.UnreachablePostgreSql);
    private static readonly (string, string) MasterSecret = ("Encryption__MasterSecret", TestSecrets.MasterSecret);

    [Fact]
    public Task Missing_provider_stops_startup() =>
        AssertStartupFailsAsync([ProviderRequired], Connection, Issuer, MasterSecret);

    [Fact]
    public Task Missing_connection_string_stops_startup() =>
        AssertStartupFailsAsync([ConnectionStringRequired], PostgreSql, Issuer, MasterSecret);

    [Fact]
    public Task Missing_issuer_stops_startup() =>
        AssertStartupFailsAsync([IssuerRequired], PostgreSql, Connection, MasterSecret);

    [Fact]
    public Task Every_missing_setting_is_named_in_one_error() =>
        AssertStartupFailsAsync([ProviderRequired, ConnectionStringRequired, IssuerRequired, MasterSecretRequired]);

    [Fact]
    public Task Unknown_provider_stops_startup() =>
        AssertStartupFailsAsync(["Database:Provider"], ("Database__Provider", "Oracle"), Connection, Issuer, MasterSecret);

    [Fact]
    public Task Malformed_postgresql_connection_string_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["ConnectionString is not a valid PostgreSql connection string."],
            PostgreSql, ("Database__ConnectionString", $"Port={Secret}"), Issuer, MasterSecret);

    [Fact]
    public Task Malformed_sqlserver_connection_string_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["ConnectionString is not a valid SqlServer connection string."],
            SqlServer, ("Database__ConnectionString", $"Connect Timeout={Secret}"), Issuer, MasterSecret);

    [Fact]
    public Task Unreachable_database_stops_startup_while_auto_migration_is_on() =>
        AssertStartupFailsAsync(["SharpId stopped because of an unrecoverable error"], PostgreSql, Connection, Issuer, MasterSecret);

    [Fact]
    public Task Missing_master_secret_stops_startup() =>
        AssertStartupFailsAsync([MasterSecretRequired], PostgreSql, Connection, Issuer);

    [Fact]
    public Task Short_master_secret_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["MasterSecret must be at least 32 bytes."], PostgreSql, Connection, Issuer, ("Encryption__MasterSecret", Secret));

    private static async Task AssertStartupFailsAsync(string[] expected, params (string Key, string Value)[] settings)
    {
        using var api = ApiProcess.Start(Urls, settings);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));

        await api.WaitForExitAsync(timeout.Token);

        Assert.Equal(1, api.ExitCode);
        Assert.All(expected, text => Assert.Contains(text, api.Output));
        Assert.DoesNotContain(Secret, api.Output + api.Errors);
    }
}
