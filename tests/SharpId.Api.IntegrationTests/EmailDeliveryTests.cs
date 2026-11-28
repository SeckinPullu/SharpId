using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpId.Api.IntegrationTests.Infrastructure;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Sends real emails through SMTP to Mailpit and follows their links.</summary>
public sealed partial class EmailDeliveryTests(PostgreSqlFixture database, MailpitFixture mailpit) : IClassFixture<MailpitFixture>
{
    private const string NewPassword = "Sharp-Id-2027";
    private static readonly TimeSpan LogWriteTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Registration_mails_a_confirmation_link_that_lets_the_user_sign_in()
    {
        var email = NewEmail();
        var (factory, connectionString) = await StartAsync(requireConfirmation: true);
        await using var _ = factory;
        using var browser = factory.CreateBrowser();

        (await RegisterAsync(browser, email)).Dispose();
        var message = await mailpit.WaitForAsync(email, "Confirm your email for Acme ID", Cancellation);
        var link = Link(message.Text, "confirm-email");
        using var confirmed = await PostFromPageAsync(browser, link.PathAndQuery, "/account/confirm-email", ("Token", Token(link)));
        using var signedIn = await LoginWithAsync(browser, email, Password);

        Assert.Equal("Acme ID", message.From.Name);
        Assert.Equal("no-reply@example.com", message.From.Address);
        Assert.Equal("https://auth.example.com", link.GetLeftPart(UriPartial.Authority));
        Assert.Matches("^\\?token=[A-Za-z0-9_-]{43}$", link.Query);
        Assert.Contains($"href=\"{link.AbsoluteUri}\"", message.Html, StringComparison.Ordinal);
        Assert.Contains("Your email is confirmed", await confirmed.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        await AssertLogsHideAsync(factory, connectionString, email, Token(link));
    }

    [Fact]
    public async Task Forgot_password_mails_a_reset_link_that_sets_a_new_password()
    {
        var email = NewEmail();
        var (factory, connectionString) = await StartAsync(requireConfirmation: false);
        await using var _ = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, email)).Dispose();

        (await PostFromPageAsync(browser, "/account/forgot-password", "/account/forgot-password", ("Email", email))).Dispose();
        var message = await mailpit.WaitForAsync(email, "Choose a new password for Acme ID", Cancellation);
        var link = Link(message.Text, "reset-password");
        using var reset = await PostFromPageAsync(
            browser, link.PathAndQuery, "/account/reset-password", ("Token", Token(link)), ("Password", NewPassword), ("ConfirmPassword", NewPassword));
        using var oldPassword = await LoginWithAsync(browser, email, Password);
        using var newPassword = await LoginWithAsync(browser, email, NewPassword);

        Assert.Contains("The link expires in 1 hour.", message.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal(HttpStatusCode.OK, oldPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, newPassword.StatusCode);
        await AssertLogsHideAsync(factory, connectionString, email, Token(link));
    }

    private async Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(bool requireConfirmation)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = database.Provider.ToString(),
            ["Database:ConnectionString"] = connectionString,
            ["Logging:Database:Enabled"] = "true",
            ["Branding:Name"] = "Acme ID",
        };

        foreach (var (key, value) in mailpit.Settings(requireConfirmation))
        {
            values[key] = value;
        }

        var factory = new SharpIdFactory(values);
        factory.CreateClient().Dispose();

        return (factory, connectionString);
    }

    // Neither the address nor the token reaches a log entry, whatever its level.
    private async Task AssertLogsHideAsync(SharpIdFactory factory, string connectionString, string email, string token)
    {
        var marker = Guid.NewGuid().ToString("N");
        factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SharpId.Tests").LogInformation("Marker {Marker}", marker);
        var deadline = DateTimeOffset.UtcNow + LogWriteTimeout;

        while (await LogCountAsync(connectionString, $"{database.Quote("Message")} LIKE '%{marker}%'") == 0)
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The log marker never reached the database.");
            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        }

        var columns = new[] { "Message", "MessageTemplate", "Exception", "Properties" };
        Assert.True(await LogCountAsync(connectionString, $"{database.Quote("Message")} LIKE '%email for user%'") > 0);
        Assert.Equal(0, await LogCountAsync(connectionString, string.Join(
            " OR ",
            columns.SelectMany(column => new[]
            {
                $"LOWER({database.Quote(column)}) LIKE '%{email.Split('@')[0]}%'",
                $"{database.Quote(column)} LIKE '%{token}%'",
            }))));
    }

    private Task<int> LogCountAsync(string connectionString, string filter) =>
        database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE {filter}");

    private static string NewEmail() => $"user{Guid.NewGuid():N}@example.com";

    private static Uri Link(string text, string page) =>
        LinkPattern().Matches(text).Select(match => new Uri(match.Value)).Single(uri => uri.AbsolutePath == $"/account/{page}");

    private static string Token(Uri link) => Uri.UnescapeDataString(link.Query["?token=".Length..]);

    [GeneratedRegex(@"https://\S+")]
    private static partial Regex LinkPattern();
}
