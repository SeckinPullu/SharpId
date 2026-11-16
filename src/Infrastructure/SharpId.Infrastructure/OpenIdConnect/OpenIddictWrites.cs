using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Persistence;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>The write patterns the client and scope registries share.</summary>
internal static class OpenIddictWrites
{
    /// <summary>Creates through a manager of its own scope, returning false when an identical create won the race.</summary>
    public static async Task<bool> TryCreateAsync<TManager>(
        IServiceScopeFactory scopeFactory,
        Func<TManager, Task> create,
        Func<TManager, Task<bool>> exists,
        CancellationToken cancellationToken)
        where TManager : notnull
    {
        try
        {
            // A scope of its own, so a failed insert leaves nothing behind in the caller's context.
            await using var scope = scopeFactory.CreateAsyncScope();
            await create(scope.ServiceProvider.GetRequiredService<TManager>());

            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Another request or replica may have created the same entry between the check and the insert.
            await using var scope = scopeFactory.CreateAsyncScope();

            if (await exists(scope.ServiceProvider.GetRequiredService<TManager>()))
            {
                return false;
            }

            throw;
        }
    }

    /// <summary>Reports OpenIddict's concurrency failures the way the unit of work reports its own.</summary>
    public static async Task WithConcurrencyConflictAsync(Func<ValueTask> write, string entity)
    {
        try
        {
            await write();
        }
        catch (OpenIddictExceptions.ConcurrencyException exception)
        {
            throw new ConcurrencyConflictException($"The {entity} changed while it was being saved.", exception);
        }
    }
}
