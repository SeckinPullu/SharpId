using Microsoft.Extensions.Hosting;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>Builds the hasher and its dummy hash at startup, so the first unknown-email sign-in is not slower.</summary>
internal sealed class PasswordHasherWarmup(IPasswordHasher hasher) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        hasher.SimulateVerification(string.Empty);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
