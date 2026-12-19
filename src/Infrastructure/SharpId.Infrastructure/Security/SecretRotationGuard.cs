using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.Security;

/// <summary>Stops a replica whose configured secrets cannot read the stored data, before it loads keys or runs jobs.</summary>
internal sealed class SecretRotationGuard(IServiceScopeFactory scopeFactory, DerivedKeys keys)
{
    /// <exception cref="SecretMismatchException">The configured secrets do not match the rotation record.</exception>
    public async Task VerifyAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var rotation = await scope.ServiceProvider.GetRequiredService<ISecretRotationRepository>().FindAsync(cancellationToken);

        if (Problem(rotation, keys) is { } problem)
        {
            throw new SecretMismatchException(problem);
        }
    }

    /// <summary>Why the secrets cannot serve the data, or null when they can.</summary>
    internal static string? Problem(SecretRotation? rotation, DerivedKeys keys)
    {
        // Without a record there is nothing to compare yet; the rotation job creates one.
        if (rotation is null)
        {
            return null;
        }

        if (keys.All.All(key => key.HexId != rotation.TargetKeyId))
        {
            return $"The stored data is encrypted with key {rotation.TargetKeyId}, which no configured secret derives. "
                + "Set the secret the data was encrypted with, and when replacing it, move the old value to Encryption__PreviousSecrets__0.";
        }

        if (!rotation.IsCompleted && !keys.HasPrevious)
        {
            return $"Re-encrypting the stored data with key {rotation.TargetKeyId} has not finished, but Encryption__PreviousSecrets is empty. "
                + "Configure the previous secret again until the secret rotation job reports that it can be removed.";
        }

        return null;
    }
}

/// <summary>Thrown when the configured secrets cannot read the stored data; the message names key ids only.</summary>
internal sealed class SecretMismatchException(string message) : Exception(message);
