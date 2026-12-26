using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Scopes;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Keeps SharpId's scopes in OpenIddict's scope store, where the server looks them up.</summary>
internal sealed class OpenIddictScopeRegistry(
    IOpenIddictScopeManager scopes,
    IServiceScopeFactory scopeFactory) : IScopeRegistry
{
    // Part of the stored data, so it never changes.
    private const string UserOnlyProperty = "user_only";

    public async Task<ScopeDto?> FindAsync(string name, CancellationToken cancellationToken = default) =>
        await scopes.FindByNameAsync(name, cancellationToken) is { } scope ? await ToDtoAsync(scope, cancellationToken) : null;

    public async Task<Page<ScopeDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        var items = new List<ScopeDto>();

        await foreach (var scope in scopes.ListAsync(page.Limit, page.Offset, cancellationToken))
        {
            items.Add(await ToDtoAsync(scope, cancellationToken));
        }

        return new Page<ScopeDto>(items, checked((int)await scopes.CountAsync(cancellationToken)));
    }

    public async Task<IReadOnlyList<ScopeDto>> FindManyAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        var found = new List<ScopeDto>();

        if (names.Count == 0)
        {
            return found;
        }

        await foreach (var scope in scopes.FindByNamesAsync([.. names], cancellationToken))
        {
            found.Add(await ToDtoAsync(scope, cancellationToken));
        }

        return found;
    }

    public async Task<bool> HasResourceAsync(string resource, CancellationToken cancellationToken = default)
    {
        // OpenIddict compares the results ordinally, whatever the database's collation.
        await foreach (var _ in scopes.FindByResourceAsync(resource, cancellationToken))
        {
            return true;
        }

        return false;
    }

    public async Task<bool> TryCreateAsync(ScopeDto scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (await scopes.FindByNameAsync(scope.Name, cancellationToken) is not null)
        {
            return false;
        }

        var descriptor = new OpenIddictScopeDescriptor { Name = scope.Name };
        Apply(descriptor, scope);

        return await OpenIddictWrites.TryCreateAsync<IOpenIddictScopeManager>(
            scopeFactory,
            async manager => await manager.CreateAsync(descriptor, cancellationToken),
            async manager => await manager.FindByNameAsync(scope.Name, cancellationToken) is not null,
            cancellationToken);
    }

    public async Task<bool> UpdateAsync(ScopeDto scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        if (await scopes.FindByNameAsync(scope.Name, cancellationToken) is not { } stored)
        {
            return false;
        }

        var descriptor = new OpenIddictScopeDescriptor();
        await scopes.PopulateAsync(descriptor, stored, cancellationToken);
        Apply(descriptor, scope);

        await OpenIddictWrites.WithConcurrencyConflictAsync(() => scopes.UpdateAsync(stored, descriptor, cancellationToken), "scope");

        return true;
    }

    public async Task<bool> DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        if (await scopes.FindByNameAsync(name, cancellationToken) is not { } stored)
        {
            return false;
        }

        await OpenIddictWrites.WithConcurrencyConflictAsync(() => scopes.DeleteAsync(stored, cancellationToken), "scope");

        return true;
    }

    private static void Apply(OpenIddictScopeDescriptor descriptor, ScopeDto scope)
    {
        descriptor.DisplayName = scope.DisplayName;
        descriptor.Description = scope.Description;
        descriptor.Resources.Clear();
        descriptor.Resources.UnionWith(scope.Resources);
        descriptor.Properties[UserOnlyProperty] = JsonSerializer.SerializeToElement(scope.UserOnly);
    }

    private async Task<ScopeDto> ToDtoAsync(object scope, CancellationToken cancellationToken) => new()
    {
        Name = (await scopes.GetNameAsync(scope, cancellationToken))!,
        DisplayName = await scopes.GetDisplayNameAsync(scope, cancellationToken),
        Description = await scopes.GetDescriptionAsync(scope, cancellationToken),
        Resources = [.. (await scopes.GetResourcesAsync(scope, cancellationToken)).Order(StringComparer.Ordinal)],
        UserOnly = (await scopes.GetPropertiesAsync(scope, cancellationToken))
            .TryGetValue(UserOnlyProperty, out var userOnly) && userOnly.ValueKind == JsonValueKind.True,
    };
}
