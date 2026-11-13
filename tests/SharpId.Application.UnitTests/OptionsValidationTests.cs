using System.ComponentModel.DataAnnotations;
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

    [Fact]
    public void Server_options_accept_an_https_issuer() =>
        Assert.Empty(Validate(new ServerOptions { Issuer = "https://auth.example.com" }));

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

    private static List<ValidationResult> Validate(object options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        return results;
    }

    private static void AssertInvalid(object options, string member) =>
        Assert.Contains(Validate(options), result => result.MemberNames.Contains(member));
}
