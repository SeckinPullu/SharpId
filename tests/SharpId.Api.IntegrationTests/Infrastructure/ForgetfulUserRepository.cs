using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Common;
using SharpId.Application.Users;
using SharpId.Domain.Entities;

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>Never finds a user by email, so a duplicate registration reaches the database like a lost race.</summary>
internal sealed class ForgetfulUserRepository(IUserRepository inner) : IUserRepository
{
    public static void Replace(IServiceCollection services)
    {
        var real = services.Single(service => service.ServiceType == typeof(IUserRepository));
        services.Remove(real);
        services.AddScoped(real.ImplementationType!);
        services.AddScoped<IUserRepository>(provider =>
            new ForgetfulUserRepository((IUserRepository)provider.GetRequiredService(real.ImplementationType!)));
    }

    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        Task.FromResult<User?>(null);

    public Task<User?> FindByIdAsync(object id, CancellationToken cancellationToken = default) =>
        inner.FindByIdAsync(id, cancellationToken);

    public Task<User?> FindByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        inner.FindByTokenHashAsync(tokenHash, cancellationToken);

    public Task<User?> FindWithRolesAsync(Guid id, CancellationToken cancellationToken = default) =>
        inner.FindWithRolesAsync(id, cancellationToken);

    public Task<User?> FindWithRecoveryCodesAsync(Guid id, CancellationToken cancellationToken = default) =>
        inner.FindWithRecoveryCodesAsync(id, cancellationToken);

    public Task<bool> ReloadAsync(User user, CancellationToken cancellationToken = default) =>
        inner.ReloadAsync(user, cancellationToken);

    public Task<Page<User>> ListAsync(UserFilter filter, PageRequest page, CancellationToken cancellationToken = default) =>
        inner.ListAsync(filter, page, cancellationToken);

    public Task AddAsync(User entity, CancellationToken cancellationToken = default) => inner.AddAsync(entity, cancellationToken);

    public void Remove(User entity) => inner.Remove(entity);
}
