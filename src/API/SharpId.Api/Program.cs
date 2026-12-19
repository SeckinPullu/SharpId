using SharpId.Api;
using SharpId.Api.Hosting;
using SharpId.Infrastructure.Logging;

// The image health check runs this before anything else, since it needs no configuration.
if (HealthProbe.IsRequested(args))
{
    return await HealthProbe.RunAsync(args, HealthProbe.LocalServer);
}

using var bootstrapLogger = SharpIdLogging.CreateBootstrapLogger();

try
{
    var app = WebApplication.CreateBuilder(args).AddSharpIdServices().Build();

    app.UseSharpIdPipeline();

    await app.RunAsync();

    // A service that stops the host for an unrecoverable reason after startup sets a non-zero code.
    return Environment.ExitCode;
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    bootstrapLogger.Fatal(exception, "SharpId stopped because of an unrecoverable error");

    return 1;
}
