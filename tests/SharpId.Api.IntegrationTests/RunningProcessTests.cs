using System.Net;
using System.Net.Sockets;
using SharpId.Api.IntegrationTests.Infrastructure;

namespace SharpId.Api.IntegrationTests;

/// <summary>Observes the real process, because console and stderr output is the behaviour under test.</summary>
public sealed class RunningProcessTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Failing_log_writes_reach_stderr_and_leave_requests_unaffected()
    {
        var url = FreeLocalUrl();
        using var api = StartWithoutDatabase(url, ("Server__Issuer", "http://localhost:8080"), ("Server__RequireHttps", "false"));
        using var client = new HttpClient { BaseAddress = new Uri(url) };

        await WaitForLiveAsync(client);
        await WaitUntilAsync(() => api.Errors.Contains("failed emitting a batch", StringComparison.Ordinal));

        using var live = await client.GetAsync("/health/live", Cancellation);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.DoesNotContain("never-log-this", api.Output + api.Errors);
    }

    [Fact]
    public async Task Turning_off_require_https_logs_a_warning()
    {
        var url = FreeLocalUrl();
        using var api = StartWithoutDatabase(url, ("Server__Issuer", "http://localhost:8080"), ("Server__RequireHttps", "false"));
        using var client = new HttpClient { BaseAddress = new Uri(url) };

        await WaitForLiveAsync(client);

        await WaitUntilAsync(() => api.Output.Contains("RequireHttps is off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Default_https_setting_logs_no_warning()
    {
        var url = FreeLocalUrl();
        using var api = StartWithoutDatabase(url, ("Server__Issuer", "https://auth.example.com"));
        using var client = new HttpClient { BaseAddress = new Uri(url) };

        await WaitForLiveAsync(client);

        Assert.DoesNotContain("RequireHttps is off", api.Output);
    }

    private static ApiProcess StartWithoutDatabase(string url, params (string Key, string Value)[] settings) =>
        ApiProcess.Start(
            url,
            [
                ("Database__Provider", "PostgreSql"),
                ("Database__ConnectionString", ApiProcess.UnreachablePostgreSql),
                ("Database__AutoMigrate", "false"),
                ("Encryption__MasterSecret", TestSecrets.MasterSecret),
                .. settings,
            ]);

    private static string FreeLocalUrl()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        return $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
    }

    private static async Task WaitForLiveAsync(HttpClient client) =>
        await WaitUntilAsync(async () =>
        {
            try
            {
                using var response = await client.GetAsync("/health/live", Cancellation);
                return response.StatusCode == HttpStatusCode.OK;
            }
            catch (HttpRequestException)
            {
                return false;
            }
        });

    private static Task WaitUntilAsync(Func<bool> condition) => WaitUntilAsync(() => Task.FromResult(condition()));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTimeOffset.UtcNow + Timeout;

        while (!await condition())
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "The condition was not met in time.");
            await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);
        }
    }
}
