using System.ComponentModel.DataAnnotations;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Options;

namespace SharpId.Application.UnitTests;

public sealed class OptionsValidationTests
{
    [Fact]
    public void Database_options_accept_a_complete_configuration() =>
        Assert.Empty(Validate(new DatabaseOptions { Provider = DatabaseProvider.SqlServer, ConnectionString = "Server=x" }));

    [Fact]
    public void Database_options_default_to_auto_migration() =>
        Assert.True(new DatabaseOptions().AutoMigrate);

    [Fact]
    public void Database_options_require_a_provider() =>
        AssertInvalid(new DatabaseOptions { ConnectionString = "Host=x" }, nameof(DatabaseOptions.Provider));

    [Fact]
    public void Database_options_reject_an_undefined_provider() =>
        AssertInvalid(
            new DatabaseOptions { Provider = (DatabaseProvider)99, ConnectionString = "Host=x" },
            nameof(DatabaseOptions.Provider));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Database_options_require_a_connection_string(string? connectionString) =>
        AssertInvalid(
            new DatabaseOptions { Provider = DatabaseProvider.PostgreSql, ConnectionString = connectionString },
            nameof(DatabaseOptions.ConnectionString));

    [Theory]
    [InlineData("https://auth.example.com")]
    [InlineData("https://auth.example.com/")]
    public void Server_options_accept_an_https_root_issuer(string issuer) =>
        Assert.Empty(Validate(new ServerOptions { Issuer = issuer }));

    [Fact]
    public void Token_options_default_to_five_minute_codes_and_fifteen_minute_access_tokens()
    {
        var options = new TokenOptions();

        Assert.Equal(TimeSpan.FromMinutes(5), options.AuthorizationCodeLifetime);
        Assert.Equal(TimeSpan.FromMinutes(15), options.AccessTokenLifetime);
        Assert.Empty(Validate(options));
    }

    [Fact]
    public void Token_options_default_to_fourteen_day_refresh_tokens() =>
        Assert.Equal(TimeSpan.FromDays(14), new TokenOptions().RefreshTokenLifetime);

    [Theory]
    [InlineData("00:59:59")]
    [InlineData("90.00:00:01")]
    public void Token_options_reject_a_refresh_token_lifetime_out_of_range(string lifetime) =>
        AssertInvalid(new TokenOptions { RefreshTokenLifetime = TimeSpan.Parse(lifetime, System.Globalization.CultureInfo.InvariantCulture) }, nameof(TokenOptions.RefreshTokenLifetime));

    [Fact]
    public void Token_options_require_refresh_tokens_to_outlive_access_tokens() =>
        AssertInvalid(
            new TokenOptions { AccessTokenLifetime = TimeSpan.FromHours(2), RefreshTokenLifetime = TimeSpan.FromHours(2) },
            nameof(TokenOptions.RefreshTokenLifetime));

    [Fact]
    public void Key_options_need_no_certificate() =>
        Assert.Empty(Validate(new KeyOptions()));

    [Theory]
    [InlineData("tls.crt", "tls.key", null)]
    [InlineData(null, null, "signing.pfx")]
    public void Key_options_accept_pem_files_or_a_pfx_file(string? certificate, string? key, string? pfx)
    {
        var options = new KeyOptions();
        options.SigningCertificates.Add(new SigningCertificateOptions { CertificatePath = certificate, KeyPath = key, PfxPath = pfx });

        Assert.Empty(Validate(options));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("tls.crt", null, null)]
    [InlineData(null, "tls.key", null)]
    [InlineData("tls.crt", "tls.key", "signing.pfx")]
    public void Key_options_reject_incomplete_or_mixed_certificate_paths(string? certificate, string? key, string? pfx)
    {
        var options = new KeyOptions();
        options.SigningCertificates.Add(new SigningCertificateOptions { CertificatePath = certificate, KeyPath = key, PfxPath = pfx });

        AssertInvalid(options, nameof(KeyOptions.SigningCertificates));
    }

    [Fact]
    public void Token_options_reject_a_code_lifetime_out_of_range() =>
        AssertInvalid(new TokenOptions { AuthorizationCodeLifetime = TimeSpan.FromHours(1) }, nameof(TokenOptions.AuthorizationCodeLifetime));

    [Fact]
    public void Token_options_reject_an_access_token_lifetime_out_of_range() =>
        AssertInvalid(new TokenOptions { AccessTokenLifetime = TimeSpan.FromSeconds(10) }, nameof(TokenOptions.AccessTokenLifetime));

    [Fact]
    public void Branding_options_default_to_sharpid()
    {
        var options = new BrandingOptions();

        Assert.Equal("SharpId", options.Name);
        Assert.Empty(Validate(options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Acme\nID")]
    [InlineData("Acme\u0007")]
    [InlineData("Acme\n")]
    [InlineData("\tAcme")]
    public void Branding_options_reject_an_empty_name_or_control_characters(string name) =>
        AssertInvalid(new BrandingOptions { Name = System.Text.RegularExpressions.Regex.Unescape(name) }, nameof(BrandingOptions.Name));

    [Fact]
    public void Branding_options_reject_a_name_longer_than_the_limit() =>
        AssertInvalid(new BrandingOptions { Name = new string('a', BrandingOptions.MaxNameLength + 1) }, nameof(BrandingOptions.Name));

    [Theory]
    [InlineData("#2557d6", null)]
    [InlineData("#2557D6", "#7aa2ff")]
    [InlineData(null, "#7aa2ff")]
    public void Branding_options_accept_hex_accent_colors(string? light, string? dark) =>
        Assert.Empty(Validate(new BrandingOptions { AccentColor = light, AccentColorDark = dark }));

    [Theory]
    [InlineData("2557d6")]
    [InlineData("#2557d")]
    [InlineData("#2557d6ff")]
    [InlineData("blue")]
    [InlineData("#2557d6;}body{")]
    [InlineData("#2557d6\n")]
    public void Branding_options_reject_accent_colors_that_are_not_hex(string color)
    {
        var value = System.Text.RegularExpressions.Regex.Unescape(color);

        AssertInvalid(new BrandingOptions { AccentColor = value }, nameof(BrandingOptions.AccentColor));
        AssertInvalid(new BrandingOptions { AccentColorDark = value }, nameof(BrandingOptions.AccentColorDark));
    }

    [Fact]
    public void Branding_options_use_the_light_accent_in_the_dark_scheme_unless_one_is_set()
    {
        Assert.Equal("#2557d6", new BrandingOptions { AccentColor = "#2557d6" }.EffectiveAccentColorDark);
        Assert.Equal("#7aa2ff", new BrandingOptions { AccentColor = "#2557d6", AccentColorDark = "#7aa2ff" }.EffectiveAccentColorDark);
        Assert.Null(new BrandingOptions().EffectiveAccentColorDark);
    }

    [Theory]
    [InlineData("/branding/logo.svg")]
    [InlineData("/branding/logo.PNG")]
    [InlineData("logo.webp")]
    [InlineData("/branding/favicon.ico")]
    public void Branding_options_accept_image_files(string path) =>
        Assert.Empty(Validate(new BrandingOptions { LogoPath = path, FaviconPath = path }));

    [Theory]
    [InlineData("/branding/logo.svg", "image/svg+xml")]
    [InlineData("/branding/logo.PNG", "image/png")]
    [InlineData("logo.webp", "image/webp")]
    [InlineData("/branding/favicon.ico", "image/x-icon")]
    [InlineData("/branding/logo.jpg", null)]
    [InlineData("/branding/logo", null)]
    public void Branding_files_take_the_content_type_of_their_extension(string path, string? contentType) =>
        Assert.Equal(contentType, BrandingOptions.AssetContentType(path));

    [Theory]
    [InlineData("#2557d6", true)]
    [InlineData("#ABCDEF", true)]
    [InlineData("#abc", false)]
    [InlineData("#2557d6\n", false)]
    [InlineData("red", false)]
    [InlineData(null, false)]
    public void Hex_colors_are_recognized(string? value, bool expected) =>
        Assert.Equal(expected, BrandingOptions.IsHexColor(value is null ? null : System.Text.RegularExpressions.Regex.Unescape(value)));

    [Theory]
    [InlineData("/branding/logo.html")]
    [InlineData("/branding/logo.svgz")]
    [InlineData("/branding/logo")]
    [InlineData("/branding/logo.jpg")]
    public void Branding_options_reject_other_files(string path)
    {
        AssertInvalid(new BrandingOptions { LogoPath = path }, nameof(BrandingOptions.LogoPath));
        AssertInvalid(new BrandingOptions { FaviconPath = path }, nameof(BrandingOptions.FaviconPath));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("tr")]
    public void Localization_options_accept_the_supported_cultures(string culture) =>
        Assert.Empty(Validate(new LocalizationOptions { DefaultCulture = culture }));

    [Theory]
    [InlineData("de")]
    [InlineData("tr-TR")]
    [InlineData("")]
    public void Localization_options_reject_other_default_cultures(string culture) =>
        AssertInvalid(new LocalizationOptions { DefaultCulture = culture }, nameof(LocalizationOptions.DefaultCulture));

    [Fact]
    public void Localization_options_default_to_english() => Assert.Equal("en", new LocalizationOptions().DefaultCulture);

    [Theory]
    [InlineData("tr", "en", "tr")]
    [InlineData("tr-TR", "en", "tr")]
    [InlineData("en-GB", "tr", "en")]
    [InlineData("de-DE", "tr", "tr")]
    [InlineData("", "tr", "tr")]
    [InlineData(null, "en", "en")]
    [InlineData("no such culture!", "tr", "tr")]
    public void Localization_options_resolve_a_culture_through_its_parents_or_the_default(string? name, string defaultCulture, string expected) =>
        Assert.Equal(expected, new LocalizationOptions { DefaultCulture = defaultCulture }.Resolve(name).Name);

    [Fact]
    public void Proxy_options_accept_cidr_ranges()
    {
        var options = new ProxyOptions { KnownNetworks = { "10.0.0.0/8", " fd00::/8 " } };

        Assert.Empty(Validate(options));
        Assert.Equal(["10.0.0.0/8", "fd00::/8"], options.ParsedKnownNetworks.Select(network => network.ToString()));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("10.0.0.0/33")]
    [InlineData("proxy")]
    public void Proxy_options_reject_anything_but_a_cidr_range(string network) =>
        AssertInvalid(new ProxyOptions { KnownNetworks = { network } }, nameof(ProxyOptions.KnownNetworks));

    [Fact]
    public void Server_options_require_https_by_default() =>
        AssertInvalid(new ServerOptions { Issuer = "http://auth.example.com" }, nameof(ServerOptions.Issuer));

    [Fact]
    public void Server_options_accept_http_when_https_is_not_required() =>
        Assert.Empty(Validate(new ServerOptions { Issuer = "http://localhost:8080", RequireHttps = false }));

    [Theory]
    [InlineData(null)]
    [InlineData("auth.example.com")]
    [InlineData("ftp://auth.example.com")]
    [InlineData("https://auth.example.com?tenant=1")]
    [InlineData("https://auth.example.com#fragment")]
    [InlineData("https://example.com/auth")]
    [InlineData("https://example.com/auth/")]
    public void Server_options_reject_an_invalid_issuer(string? issuer) =>
        AssertInvalid(new ServerOptions { Issuer = issuer }, nameof(ServerOptions.Issuer));

    [Fact]
    public void Logging_options_default_to_thirty_days_with_database_logging_on()
    {
        var options = new LoggingOptions();

        Assert.Equal(30, options.RetentionDays);
        Assert.True(options.Database.Enabled);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3651)]
    public void Logging_options_reject_out_of_range_retention(int days) =>
        AssertInvalid(new LoggingOptions { RetentionDays = days }, nameof(LoggingOptions.RetentionDays));

    [Fact]
    public void Encryption_options_accept_a_32_byte_secret() =>
        Assert.Empty(Validate(new EncryptionOptions { MasterSecret = new string('s', 32) }));

    [Fact]
    public void Encryption_options_count_bytes_rather_than_characters() =>
        Assert.Empty(Validate(new EncryptionOptions { MasterSecret = new string('ç', 16) }));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Encryption_options_require_a_secret(string? secret) =>
        AssertInvalid(new EncryptionOptions { MasterSecret = secret }, nameof(EncryptionOptions.MasterSecret));

    [Fact]
    public void Encryption_options_reject_a_short_secret() =>
        AssertInvalid(new EncryptionOptions { MasterSecret = new string('s', 31) }, nameof(EncryptionOptions.MasterSecret));

    [Fact]
    public void Encryption_options_accept_distinct_previous_secrets() =>
        Assert.Empty(Validate(Encryption(new string('m', 32), new string('a', 32), new string('b', 32))));

    [Theory]
    [InlineData("")]
    [InlineData("short-previous-secret")]
    public void Encryption_options_reject_a_short_previous_secret_without_echoing_it(string previous)
    {
        var results = Validate(Encryption(new string('m', 32), previous));

        var result = Assert.Single(results);
        Assert.Equal("PreviousSecrets:0 must be at least 32 bytes.", result.ErrorMessage);
        Assert.Contains(nameof(EncryptionOptions.PreviousSecrets), result.MemberNames);
    }

    [Fact]
    public void Encryption_options_reject_a_previous_secret_equal_to_the_master_secret()
    {
        var secret = new string('m', 32);

        var result = Assert.Single(Validate(Encryption(secret, new string('a', 32), secret)));

        Assert.Equal("PreviousSecrets:1 equals MasterSecret.", result.ErrorMessage);
    }

    [Fact]
    public void Encryption_options_reject_a_repeated_previous_secret()
    {
        var previous = new string('a', 32);

        var result = Assert.Single(Validate(Encryption(new string('m', 32), previous, new string('b', 32), previous)));

        Assert.Equal("PreviousSecrets:2 repeats an earlier entry.", result.ErrorMessage);
    }

    [Fact]
    public void Encryption_options_default_to_no_previous_secrets() =>
        Assert.Empty(new EncryptionOptions().PreviousSecrets);

    [Fact]
    public void Registration_options_default_to_enabled() =>
        Assert.True(new RegistrationOptions().Enabled);

    [Fact]
    public void Password_hashing_options_default_to_the_minimum_iterations()
    {
        var options = new PasswordHashingOptions();

        Assert.Equal(210_000, options.Iterations);
        Assert.Empty(Validate(options));
    }

    [Fact]
    public void Password_hashing_options_reject_fewer_iterations() =>
        AssertInvalid(new PasswordHashingOptions { Iterations = 209_999 }, nameof(PasswordHashingOptions.Iterations));

    [Fact]
    public void Bootstrap_options_without_a_secret_disable_the_admin_api()
    {
        var options = new BootstrapOptions();

        Assert.False(options.AdminApiEnabled);
        Assert.Empty(Validate(options));
    }

    [Fact]
    public void Bootstrap_options_reject_a_short_admin_secret() =>
        AssertInvalid(new BootstrapOptions { AdminClientSecret = new string('s', 31) }, nameof(BootstrapOptions.AdminClientSecret));

    [Fact]
    public void Bootstrap_options_accept_an_admin_secret_of_32_characters() =>
        Assert.Empty(Validate(new BootstrapOptions { AdminClientSecret = new string('s', 32) }));

    [Theory]
    [InlineData(ClientType.Confidential, null)]
    [InlineData(ClientType.Confidential, "short-secret")]
    [InlineData(ClientType.Public, "public-clients-have-no-secret-at-all")]
    public void Bootstrap_options_reject_a_client_secret_that_does_not_fit_the_type(ClientType type, string? secret)
    {
        var options = new BootstrapOptions();
        options.Clients.Add(new DeclaredClient { ClientId = "app", Type = type, ClientSecret = secret });

        AssertInvalid(options, nameof(BootstrapOptions.Clients));
    }

    [Fact]
    public void Api_docs_options_follow_the_environment_unless_set() =>
        Assert.Null(new ApiDocsOptions().Enabled);

    [Fact]
    public void Cache_options_default_to_memory_with_five_minute_entries()
    {
        var options = new CacheOptions();

        Assert.Empty(Validate(options));
        Assert.Equal(CacheProvider.Memory, options.Provider);
        Assert.Equal("sharpid:", options.InstanceName);
        Assert.Equal(TimeSpan.FromMinutes(5), options.EntryLifetime);
    }

    [Fact]
    public void Cache_options_accept_redis_with_a_connection_string() =>
        Assert.Empty(Validate(new CacheOptions { Provider = CacheProvider.Redis, ConnectionString = "redis:6379" }));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Cache_options_require_a_connection_string_for_redis(string? connectionString) =>
        AssertInvalid(new CacheOptions { Provider = CacheProvider.Redis, ConnectionString = connectionString }, nameof(CacheOptions.ConnectionString));

    [Fact]
    public void Cache_options_reject_an_undefined_provider() =>
        AssertInvalid(new CacheOptions { Provider = (CacheProvider)99 }, nameof(CacheOptions.Provider));

    [Fact]
    public void Cache_options_require_an_instance_name() =>
        AssertInvalid(new CacheOptions { InstanceName = "" }, nameof(CacheOptions.InstanceName));

    [Theory]
    [InlineData("00:00:09")]
    [InlineData("01:00:01")]
    public void Cache_options_reject_an_entry_lifetime_out_of_range(string lifetime) =>
        AssertInvalid(
            new CacheOptions { EntryLifetime = TimeSpan.Parse(lifetime, System.Globalization.CultureInfo.InvariantCulture) },
            nameof(CacheOptions.EntryLifetime));

    [Fact]
    public void Email_options_default_to_no_provider_and_optional_confirmation()
    {
        var options = new EmailOptions();

        Assert.Empty(Validate(options));
        Assert.Equal(EmailProvider.None, options.Provider);
        Assert.False(options.Enabled);
        Assert.False(options.RequireConfirmation);
        Assert.Equal(587, options.Smtp.Port);
        Assert.Null(options.Smtp.Security);
        Assert.Equal(SmtpSecurity.StartTls, options.Smtp.ResolvedSecurity);
        Assert.Null(options.From.Name);
        Assert.Equal(TimeSpan.FromHours(24), options.ConfirmationTokenLifetime);
        Assert.Equal(TimeSpan.FromHours(1), options.PasswordResetTokenLifetime);
    }

    [Fact]
    public void Email_options_accept_smtp_with_a_host_and_a_sender() =>
        Assert.Empty(Validate(Smtp()));

    [Fact]
    public void Email_options_reject_required_confirmation_without_a_provider() =>
        AssertInvalid(new EmailOptions { RequireConfirmation = true }, nameof(EmailOptions.RequireConfirmation));

    [Fact]
    public void Email_options_accept_required_confirmation_with_smtp()
    {
        var options = Smtp();
        options.RequireConfirmation = true;

        Assert.Empty(Validate(options));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Email_options_require_a_host_for_smtp(string? host)
    {
        var options = Smtp();
        options.Smtp.Host = host;

        AssertInvalid(options, nameof(EmailOptions.Smtp));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-an-address")]
    public void Email_options_require_a_valid_sender_for_smtp(string? address)
    {
        var options = Smtp();
        options.From.Address = address;

        AssertInvalid(options, nameof(EmailOptions.From));
    }

    [Fact]
    public void Email_options_reject_a_sender_name_with_control_characters()
    {
        var options = Smtp();
        options.From.Name = "Acme\r\nBcc: x@example.com";

        AssertInvalid(options, nameof(EmailOptions.From));
    }

    [Theory]
    [InlineData(587, null, SmtpSecurity.StartTls)]
    [InlineData(25, null, SmtpSecurity.StartTls)]
    [InlineData(465, null, SmtpSecurity.SslOnConnect)]
    [InlineData(465, SmtpSecurity.Auto, SmtpSecurity.Auto)]
    [InlineData(465, SmtpSecurity.None, SmtpSecurity.None)]
    [InlineData(1025, SmtpSecurity.None, SmtpSecurity.None)]
    [InlineData(587, SmtpSecurity.SslOnConnect, SmtpSecurity.SslOnConnect)]
    public void Smtp_security_defaults_by_port_and_an_explicit_setting_wins(int port, SmtpSecurity? security, SmtpSecurity expected) =>
        Assert.Equal(expected, new SmtpOptions { Port = port, Security = security }.ResolvedSecurity);

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void Email_options_reject_a_port_out_of_range(int port)
    {
        var options = Smtp();
        options.Smtp.Port = port;

        AssertInvalid(options, nameof(EmailOptions.Smtp));
    }

    [Fact]
    public void Email_options_reject_an_undefined_provider_or_security()
    {
        AssertInvalid(new EmailOptions { Provider = (EmailProvider)99 }, nameof(EmailOptions.Provider));

        var options = Smtp();
        options.Smtp.Security = (SmtpSecurity)99;
        AssertInvalid(options, nameof(EmailOptions.Smtp));
    }

    [Theory]
    [InlineData("00:59:59")]
    [InlineData("7.00:00:01")]
    public void Email_options_reject_a_confirmation_lifetime_out_of_range(string lifetime) =>
        AssertInvalid(
            new EmailOptions { ConfirmationTokenLifetime = TimeSpan.Parse(lifetime, System.Globalization.CultureInfo.InvariantCulture) },
            nameof(EmailOptions.ConfirmationTokenLifetime));

    [Theory]
    [InlineData("00:04:59")]
    [InlineData("1.00:00:01")]
    public void Email_options_reject_a_reset_lifetime_out_of_range(string lifetime) =>
        AssertInvalid(
            new EmailOptions { PasswordResetTokenLifetime = TimeSpan.Parse(lifetime, System.Globalization.CultureInfo.InvariantCulture) },
            nameof(EmailOptions.PasswordResetTokenLifetime));

    [Fact]
    public void Lockout_options_default_to_five_attempts_a_fifteen_minute_lockout_and_a_one_hour_window()
    {
        var options = new LockoutOptions();

        Assert.Equal(5, options.MaxFailedAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), options.Duration);
        Assert.Equal(TimeSpan.FromHours(1), options.FailureWindow);
        Assert.Empty(Validate(options));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(20)]
    public void Lockout_options_accept_attempts_within_range(int attempts) =>
        Assert.Empty(Validate(new LockoutOptions { MaxFailedAttempts = attempts }));

    [Theory]
    [InlineData(2)]
    [InlineData(21)]
    public void Lockout_options_reject_attempts_out_of_range(int attempts) =>
        AssertInvalid(new LockoutOptions { MaxFailedAttempts = attempts }, nameof(LockoutOptions.MaxFailedAttempts));

    [Theory]
    [InlineData("00:00:59")]
    [InlineData("1.00:00:01")]
    public void Lockout_options_reject_a_duration_out_of_range(string duration) =>
        AssertInvalid(new LockoutOptions { Duration = Time(duration) }, nameof(LockoutOptions.Duration));

    [Theory]
    [InlineData("00:00:59")]
    [InlineData("1.00:00:01")]
    public void Lockout_options_reject_a_failure_window_out_of_range(string window) =>
        AssertInvalid(new LockoutOptions { FailureWindow = Time(window) }, nameof(LockoutOptions.FailureWindow));

    [Theory]
    [InlineData("00:01:00")]
    [InlineData("1.00:00:00")]
    public void Lockout_options_accept_times_at_the_bounds(string value) =>
        Assert.Empty(Validate(new LockoutOptions { Duration = Time(value), FailureWindow = Time(value) }));

    [Fact]
    public void Rate_limiting_options_default_to_on_with_20_account_and_120_token_requests_a_minute()
    {
        var options = new RateLimitingOptions();

        Assert.True(options.Enabled);
        Assert.Equal(20, options.Account.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.Account.Window);
        Assert.Equal(120, options.Token.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.Token.Window);
        Assert.Equal(10, options.ClientMetadata.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.ClientMetadata.Window);
        Assert.Empty(Validate(options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10_001)]
    public void Rate_limiting_options_reject_a_permit_limit_out_of_range(int limit)
    {
        AssertInvalid(new RateLimitingOptions { Account = { PermitLimit = limit } }, nameof(RateLimitingOptions.Account));
        AssertInvalid(new RateLimitingOptions { Token = { PermitLimit = limit } }, nameof(RateLimitingOptions.Token));
        AssertInvalid(new RateLimitingOptions { ClientMetadata = { PermitLimit = limit } }, nameof(RateLimitingOptions.ClientMetadata));
    }

    [Theory]
    [InlineData("00:00:00.999")]
    [InlineData("01:00:01")]
    public void Rate_limiting_options_reject_a_window_out_of_range(string window)
    {
        AssertInvalid(new RateLimitingOptions { Account = { Window = Time(window) } }, nameof(RateLimitingOptions.Account));
        AssertInvalid(new RateLimitingOptions { Token = { Window = Time(window) } }, nameof(RateLimitingOptions.Token));
        AssertInvalid(new RateLimitingOptions { ClientMetadata = { Window = Time(window) } }, nameof(RateLimitingOptions.ClientMetadata));
    }

    [Fact]
    public void Rate_limiting_options_accept_values_at_the_bounds() =>
        Assert.Empty(Validate(new RateLimitingOptions
        {
            Account = { PermitLimit = 1, Window = TimeSpan.FromSeconds(1) },
            Token = { PermitLimit = 10_000, Window = TimeSpan.FromHours(1) },
        }));

    [Fact]
    public void Rate_limiting_options_name_the_policy_in_the_error() =>
        Assert.Contains(
            Validate(new RateLimitingOptions { Token = { PermitLimit = 0 } }),
            result => result.ErrorMessage!.StartsWith("Token: ", StringComparison.Ordinal));

    [Fact]
    public void Client_metadata_options_are_off_and_empty_by_default()
    {
        var options = new ClientMetadataOptions();

        Assert.False(options.Enabled);
        Assert.Empty(Validate(options));
    }

    [Fact]
    public void Client_metadata_options_need_a_host_once_enabled() =>
        AssertInvalid(new ClientMetadataOptions { Enabled = true }, nameof(ClientMetadataOptions.AllowedHosts));

    [Theory]
    [InlineData("client.example.com")]
    [InlineData("client.example.com:443")]
    [InlineData("client.example.com:8443")]
    [InlineData("xn--bcher-kva.example")]
    [InlineData("localhost:8443")]
    [InlineData("192.0.2.1")]
    [InlineData("[2001:db8::1]:8443")]
    public void Client_metadata_options_accept_a_host_with_or_without_a_port(string host) =>
        Assert.Empty(Validate(new ClientMetadataOptions { Enabled = true, AllowedHosts = { host } }));

    [Theory]
    [InlineData("")]
    [InlineData(" client.example.com")]
    [InlineData("https://client.example.com")]
    [InlineData("client.example.com/")]
    [InlineData("client.example.com/oauth")]
    [InlineData("Client.example.com")]
    [InlineData("*.example.com")]
    [InlineData("*")]
    [InlineData("user@client.example.com")]
    [InlineData("client.example.com:")]
    [InlineData("client.example.com:0")]
    [InlineData("client.example.com:99999")]
    [InlineData("client.example.com?a")]
    [InlineData("bücher.example")]
    public void Client_metadata_options_reject_anything_but_a_host(string host) =>
        AssertInvalid(new ClientMetadataOptions { AllowedHosts = { host } }, nameof(ClientMetadataOptions.AllowedHosts));

    [Theory]
    [InlineData("sharpid.admin")]
    [InlineData("sharpid.anything")]
    [InlineData("Orders Read")]
    [InlineData("")]
    public void Client_metadata_options_reject_reserved_and_malformed_scopes(string scope) =>
        AssertInvalid(new ClientMetadataOptions { AllowedScopes = { "openid", scope } }, nameof(ClientMetadataOptions.AllowedScopes));

    private static TimeSpan Time(string value) => TimeSpan.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static EmailOptions Smtp() => new()
    {
        Provider = EmailProvider.Smtp,
        From = { Address = "no-reply@example.com" },
        Smtp = { Host = "smtp.example.com" },
    };

    private static EncryptionOptions Encryption(string masterSecret, params string[] previousSecrets)
    {
        var options = new EncryptionOptions { MasterSecret = masterSecret };

        foreach (var secret in previousSecrets)
        {
            options.PreviousSecrets.Add(secret);
        }

        return options;
    }

    private static List<ValidationResult> Validate(object options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        return results;
    }

    private static void AssertInvalid(object options, string member) =>
        Assert.Contains(Validate(options), result => result.MemberNames.Contains(member));
}
