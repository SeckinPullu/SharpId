using SharpId.Api;
using SharpId.Infrastructure.Logging;

using var bootstrapLogger = SharpIdLogging.CreateBootstrapLogger();

try
{
    var app = WebApplication.CreateBuilder(args).AddSharpIdServices().Build();

    app.UseSharpIdPipeline();

    await app.RunAsync();

    return 0;
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    bootstrapLogger.Fatal(exception, "SharpId stopped because of an unrecoverable error");

    return 1;
}
