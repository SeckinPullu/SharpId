using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Persistence;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Runs a write from another scope right before the next save, as a concurrent request would, and counts conflicts.</summary>
internal sealed class InterferingUnitOfWork(
    IUnitOfWork inner, IServiceScopeFactory scopes, IHttpContextAccessor requests, InterferingUnitOfWork.Interference interference)
    : IUnitOfWork
{
    public static Interference Replace(IServiceCollection services)
    {
        var interference = new Interference();
        var real = services.Single(service => service.ServiceType == typeof(IUnitOfWork));
        services.Remove(real);
        services.AddScoped(real.ImplementationType!);
        services.AddSingleton(interference);
        services.AddHttpContextAccessor();
        services.AddScoped<IUnitOfWork>(provider => new InterferingUnitOfWork(
            (IUnitOfWork)provider.GetRequiredService(real.ImplementationType!),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IHttpContextAccessor>(),
            interference));

        return interference;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Only a request's save is interfered with: a background job saving first would use the write up before the request reads.
        if (requests.HttpContext is not null && Interlocked.Exchange(ref interference.Next, null) is { } write)
        {
            await using var scope = scopes.CreateAsyncScope();
            await write(scope.ServiceProvider);
        }

        try
        {
            return await inner.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            Interlocked.Increment(ref interference.Conflicts);

            throw;
        }
    }

    public void DiscardChanges() => inner.DiscardChanges();

    internal sealed class Interference
    {
        /// <summary>The write to run once, before the next save.</summary>
        public Func<IServiceProvider, Task>? Next;

        public int Conflicts;
    }
}
