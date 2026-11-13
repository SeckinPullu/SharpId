using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Reports ready only once the server keys are loaded.</summary>
internal sealed class ServerKeysHealthCheck(ServerKeyRing ring) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(ring.IsLoaded
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(context.Registration.FailureStatus, "The server keys are not loaded yet."));
}
