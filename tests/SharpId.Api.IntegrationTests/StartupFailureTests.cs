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

    private const string ProviderKey = "Database__Provider";
    private const string ConnectionStringKey = "Database__ConnectionString";
    private const string IssuerKey = "Server__Issuer";
    private const string MasterSecretKey = "Encryption__MasterSecret";

    private static readonly Dictionary<string, string> ValidSettings = new()
    {
        [ProviderKey] = "PostgreSql",
        [ConnectionStringKey] = ApiProcess.UnreachablePostgreSql,
        [IssuerKey] = "https://auth.example.com",
        [MasterSecretKey] = TestSecrets.MasterSecret,
    };

    [Fact]
    public Task Missing_provider_stops_startup() =>
        AssertStartupFailsAsync([ProviderRequired], Without(ProviderKey));

    [Fact]
    public Task Missing_connection_string_stops_startup() =>
        AssertStartupFailsAsync([ConnectionStringRequired], Without(ConnectionStringKey));

    [Fact]
    public Task Missing_issuer_stops_startup() =>
        AssertStartupFailsAsync([IssuerRequired], Without(IssuerKey));

    [Fact]
    public Task Missing_master_secret_stops_startup() =>
        AssertStartupFailsAsync([MasterSecretRequired], Without(MasterSecretKey));

    [Fact]
    public Task Every_missing_setting_is_named_in_one_error() =>
        AssertStartupFailsAsync([ProviderRequired, ConnectionStringRequired, IssuerRequired, MasterSecretRequired], []);

    [Fact]
    public Task Unknown_provider_stops_startup() =>
        AssertStartupFailsAsync(["Database:Provider"], With((ProviderKey, "Oracle")));

    [Fact]
    public Task Client_metadata_without_an_allowed_host_stops_startup() =>
        AssertStartupFailsAsync(["AllowedHosts needs at least one host"], With(("ClientMetadata:Enabled", "true")));

    [Fact]
    public Task A_reserved_scope_for_metadata_clients_stops_startup() =>
        AssertStartupFailsAsync(["'sharpid.admin' is reserved"], With(("ClientMetadata:AllowedScopes:0", "sharpid.admin")));

    [Fact]
    public Task Malformed_postgresql_connection_string_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["ConnectionString is not a valid PostgreSql connection string."],
            With((ConnectionStringKey, $"Port={Secret}")));

    [Fact]
    public Task Malformed_sqlserver_connection_string_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["ConnectionString is not a valid SqlServer connection string."],
            With((ProviderKey, "SqlServer"), (ConnectionStringKey, $"Connect Timeout={Secret}")));

    [Fact]
    public Task Short_master_secret_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(["MasterSecret must be at least 32 bytes."], With((MasterSecretKey, Secret)));

    [Fact]
    public Task A_short_previous_secret_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(["PreviousSecrets:0 must be at least 32 bytes."], With(("Encryption__PreviousSecrets__0", Secret)));

    [Fact]
    public Task An_issuer_with_a_path_stops_startup() =>
        AssertStartupFailsAsync(["Issuer must be a root URL without a path."], With((IssuerKey, "https://example.com/auth")));

    [Fact]
    public Task A_branding_name_with_control_characters_stops_startup() =>
        AssertStartupFailsAsync(["Name must not contain control characters."], With(("Branding__Name", "Acme\tID")));

    [Fact]
    public Task Branding_colors_and_files_of_the_wrong_form_stop_startup() =>
        AssertStartupFailsAsync(
            ["AccentColorDark must be a color in the form #rrggbb.", "LogoPath must end in .svg, .png, .webp, .ico."],
            With(("Branding__AccentColorDark", "red"), ("Branding__LogoPath", "/branding/logo.html")));

    [Fact]
    public Task A_missing_branding_file_stops_startup_without_echoing_its_path() =>
        AssertStartupFailsAsync(
            ["Branding:FaviconPath names a file that does not exist."], With(("Branding__FaviconPath", $"/missing/{Secret}.ico")));

    [Fact]
    public Task An_unsupported_default_culture_stops_startup() =>
        AssertStartupFailsAsync(["DefaultCulture must be one of en, tr."], With(("Localization__DefaultCulture", "de")));

    [Fact]
    public Task A_refresh_token_lifetime_shorter_than_access_tokens_stops_startup() =>
        AssertStartupFailsAsync(
            ["RefreshTokenLifetime must exceed AccessTokenLifetime."],
            With(("Tokens__AccessTokenLifetime", "02:00:00"), ("Tokens__RefreshTokenLifetime", "01:30:00")));

    [Fact]
    public Task A_missing_signing_certificate_stops_startup() =>
        AssertStartupFailsAsync(
            ["The signing certificate /missing/tls.crt cannot be read"],
            With(("Keys__SigningCertificates__0__CertificatePath", "/missing/tls.crt"), ("Keys__SigningCertificates__0__KeyPath", "/missing/tls.key")));

    [Fact]
    public Task A_known_network_that_is_not_a_cidr_range_stops_startup() =>
        AssertStartupFailsAsync(["KnownNetworks entry 'proxy' is not a CIDR range"], With(("Proxy__KnownNetworks__0", "proxy")));

    [Fact]
    public Task A_short_admin_client_secret_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["AdminClientSecret must be at least 32 characters long."], With(("Bootstrap__AdminClientSecret", Secret)));

    [Fact]
    public Task The_redis_cache_without_a_connection_string_stops_startup() =>
        AssertStartupFailsAsync(["ConnectionString is required for the Redis cache provider."], With(("Cache__Provider", "Redis")));

    [Fact]
    public Task Malformed_redis_connection_string_stops_startup_without_echoing_it() =>
        AssertStartupFailsAsync(
            ["ConnectionString is not a valid Redis connection string."],
            With(("Cache__Provider", "Redis"), ("Cache__ConnectionString", $"redis:6379,Port={Secret}")));

    [Fact]
    public Task A_cache_entry_lifetime_out_of_range_stops_startup() =>
        AssertStartupFailsAsync(["EntryLifetime"], With(("Cache__EntryLifetime", "02:00:00")));

    [Fact]
    public Task Required_email_confirmation_without_a_provider_stops_startup() =>
        AssertStartupFailsAsync(
            ["RequireConfirmation needs an email provider that sends, such as Smtp."], With(("Email__RequireConfirmation", "true")));

    [Fact]
    public Task The_smtp_provider_without_a_host_or_sender_stops_startup_without_echoing_the_password() =>
        AssertStartupFailsAsync(
            ["Smtp:Host is required for the Smtp email provider.", "From:Address is required for the Smtp email provider."],
            With(("Email__Provider", "Smtp"), ("Email__Smtp__Password", Secret)));

    [Fact]
    public Task Lockout_settings_out_of_range_stop_startup() =>
        AssertStartupFailsAsync(
            ["The field MaxFailedAttempts must be between 3 and 20.", "The field FailureWindow must be between 00:01:00 and 1.00:00:00."],
            With(("Lockout__MaxFailedAttempts", "2"), ("Lockout__FailureWindow", "2.00:00:00")));

    [Fact]
    public Task Rate_limit_settings_out_of_range_stop_startup() =>
        AssertStartupFailsAsync(
            ["Account: The field Window must be between 00:00:01 and 01:00:00.", "Token: The field PermitLimit must be between 1 and 10000."],
            With(("RateLimiting__Account__Window", "02:00:00"), ("RateLimiting__Token__PermitLimit", "0")));

    [Fact]
    public Task Unreachable_database_stops_startup_while_auto_migration_is_on() =>
        AssertStartupFailsAsync(["SharpId stopped because of an unrecoverable error"], With());

    private static (string Key, string Value)[] Without(string key) =>
        ValidSettings.Where(setting => setting.Key != key).Select(setting => (setting.Key, setting.Value)).ToArray();

    private static (string Key, string Value)[] With(params (string Key, string Value)[] overrides)
    {
        var settings = new Dictionary<string, string>(ValidSettings);

        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        return settings.Select(setting => (setting.Key, setting.Value)).ToArray();
    }

    private static async Task AssertStartupFailsAsync(string[] expected, (string Key, string Value)[] settings)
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
