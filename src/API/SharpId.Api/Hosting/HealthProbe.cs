namespace SharpId.Api.Hosting;

/// <summary>Asks the local server for its health, so the shell-less image can check itself without curl.</summary>
internal static class HealthProbe
{
    public const string Command = "health";
    public const int Healthy = 0;
    public const int Unhealthy = 1;
    public const int InvalidArguments = 2;

    public static readonly Uri LocalServer = new("http://127.0.0.1:8080");

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private static readonly string[] Checks = ["ready", "live"];

    public static bool IsRequested(string[] args) => args.Length > 0 && args[0] == Command;

    public static async Task<int> RunAsync(string[] args, Uri server)
    {
        if (args is not [Command, var check] || !Checks.Contains(check, StringComparer.Ordinal))
        {
            await Console.Error.WriteLineAsync("Usage: dotnet SharpId.Api.dll health ready|live");

            return InvalidArguments;
        }

        using var client = new HttpClient(CreateHandler()) { BaseAddress = server, Timeout = Timeout };

        try
        {
            using var response = await client.GetAsync(new Uri($"/health/{check}", UriKind.Relative));
            await Console.Out.WriteLineAsync($"/health/{check} answered {(int)response.StatusCode}");

            return response.IsSuccessStatusCode ? Healthy : Unhealthy;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            await Console.Out.WriteLineAsync($"/health/{check} failed: {exception.GetType().Name}");

            return Unhealthy;
        }
    }

    // Docker can pass HTTP_PROXY into containers, which would send this loopback request to the proxy.
    internal static SocketsHttpHandler CreateHandler() => new() { UseProxy = false };
}
