using System.Diagnostics;
using System.Text;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Runs the real API process and captures everything it prints.</summary>
internal sealed class ApiProcess : IDisposable
{
    public const string UnreachablePostgreSql = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=never-log-this;Timeout=1";

    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _errors = new();

    private ApiProcess(Process process)
    {
        _process = process;
        _process.OutputDataReceived += (_, line) => Append(_output, line.Data);
        _process.ErrorDataReceived += (_, line) => Append(_errors, line.Data);
    }

    public int ExitCode => _process.ExitCode;

    public string Output => Read(_output);

    public string Errors => Read(_errors);

    public static ApiProcess Start(string urls, params (string Key, string Value)[] settings) => Start(urls, [], settings);

    public static ApiProcess Start(string urls, string[] arguments, params (string Key, string Value)[] settings)
    {
        var apiPath = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo("dotnet", [apiPath, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(apiPath),
        };
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_URLS"] = urls;

        foreach (var (key, value) in settings)
        {
            startInfo.Environment[key] = value;
        }

        var api = new ApiProcess(Process.Start(startInfo)!);
        api._process.BeginOutputReadLine();
        api._process.BeginErrorReadLine();

        return api;
    }

    public Task WaitForExitAsync(CancellationToken cancellationToken) => _process.WaitForExitAsync(cancellationToken);

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
        }

        _process.Dispose();
    }

    private static void Append(StringBuilder target, string? line)
    {
        lock (target)
        {
            target.AppendLine(line);
        }
    }

    private static string Read(StringBuilder source)
    {
        lock (source)
        {
            return source.ToString();
        }
    }
}
