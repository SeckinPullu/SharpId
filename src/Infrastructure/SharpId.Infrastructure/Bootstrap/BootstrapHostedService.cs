using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Bootstrap;

namespace SharpId.Infrastructure.Bootstrap;

/// <summary>Runs the bootstrap after migrations and before the server keys load, so a ready replica has its clients.</summary>
internal sealed class BootstrapHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<BootstrapHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RunAsync(cancellationToken);
        }
        // A replica starting at the same time saved the same change first, such as the new admin secret.
        // A second run on fresh state sees that change and finds nothing left to do; any other failure stops startup.
        catch (ConcurrencyConflictException exception)
        {
            logger.LogInformation(exception, "Another replica bootstrapped at the same time; running the bootstrap again");
            await RunAsync(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var bootstrap = scope.ServiceProvider.GetRequiredService<BootstrapService>();

        if (bootstrap.HasWork)
        {
            await bootstrap.RunAsync(cancellationToken);
        }
    }
}
