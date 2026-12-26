using FluentValidation;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using SharpId.Application.Common;

namespace SharpId.Application.Scopes;

/// <summary>Manages the scopes clients can request; the OpenID Connect scopes and the admin scope are built in.</summary>
public sealed class ScopeService(
    IScopeRegistry scopes,
    IClientRegistry clients,
    IValidator<ScopeRequest> validator)
{
    // The built-in scopes live in the server's configuration rather than the database.
    private static readonly IReadOnlyList<ScopeDto> BuiltInScopes =
    [
        .. StandardScopes.All.Select(name => new ScopeDto
        {
            Name = name,
            DisplayName = name,
            Description = StandardScopes.Describe(name).Description,
            UserOnly = true,
            BuiltIn = true,
        }),
        new ScopeDto
        {
            Name = AdminApi.Scope,
            DisplayName = AdminApi.ScopeDisplayName,
            Resources = [AdminApi.Resource],
            BuiltIn = true,
        },
    ];

    /// <summary>True for the OpenID Connect scopes and the admin scope.</summary>
    public static bool IsBuiltIn(string name) => BuiltInScopes.Any(scope => scope.Name == name);

    /// <summary>The built-in scopes first, then the stored ones.</summary>
    public async Task<Result<Page<ScopeDto>>> ListAsync(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (page.Validate() is { Count: > 0 } errors)
        {
            return Result.Failure<Page<ScopeDto>>(errors);
        }

        var builtIn = BuiltInScopes.Skip(page.Offset).Take(page.Limit).ToList();
        var stored = await scopes.ListAsync(
            new PageRequest(Math.Max(0, page.Offset - BuiltInScopes.Count), Math.Max(1, page.Limit - builtIn.Count)),
            cancellationToken);
        var items = builtIn.Count == page.Limit ? builtIn : [.. builtIn, .. stored.Items.Take(page.Limit - builtIn.Count)];

        return Result.Success(new Page<ScopeDto>(items, BuiltInScopes.Count + stored.Total));
    }

    public async Task<Result<ScopeDto>> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (BuiltInScopes.FirstOrDefault(scope => scope.Name == name) is { } builtIn)
        {
            return Result.Success(builtIn);
        }

        return await scopes.FindAsync(name, cancellationToken) is { } scope
            ? Result.Success(scope)
            : Result.Failure<ScopeDto>(ScopeErrors.NotFound);
    }

    public async Task<Result<ScopeDto>> CreateAsync(ScopeRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await ValidateAsync(request, cancellationToken) is { Count: > 0 } errors)
        {
            return Result.Failure<ScopeDto>(errors);
        }

        var scope = request.ToDto();

        return await scopes.TryCreateAsync(scope, cancellationToken)
            ? Result.Success(scope)
            : Result.Failure<ScopeDto>(ScopeErrors.Exists);
    }

    public async Task<Result<ScopeDto>> UpdateAsync(string name, ScopeRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var existing = await FindChangeableAsync(name, cancellationToken);

        if (!existing.IsSuccess)
        {
            return existing;
        }

        if (request.Name is not null && request.Name != name)
        {
            return Result.Failure<ScopeDto>(ScopeErrors.NameChanged);
        }

        var replacement = request with { Name = name };

        if (await ValidateAsync(replacement, cancellationToken) is { Count: > 0 } errors)
        {
            return Result.Failure<ScopeDto>(errors);
        }

        var scope = replacement.ToDto();

        return await scopes.UpdateAsync(scope, cancellationToken)
            ? Result.Success(scope)
            : Result.Failure<ScopeDto>(ScopeErrors.NotFound);
    }

    /// <summary>Refuses while a client may request the scope, so no client loses access without the admin noticing.</summary>
    public async Task<Result> DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        var existing = await FindChangeableAsync(name, cancellationToken);

        if (!existing.IsSuccess)
        {
            return existing;
        }

        if (await clients.ListUsingScopeAsync(name, cancellationToken) is { Count: > 0 } clientIds)
        {
            return Result.Failure(ScopeErrors.InUse(clientIds));
        }

        return await scopes.DeleteAsync(name, cancellationToken) ? Result.Success() : Result.Failure(ScopeErrors.NotFound);
    }

    internal async Task<IReadOnlyList<Error>> ValidateAsync(ScopeRequest request, CancellationToken cancellationToken) =>
        Validation.ToErrors(await validator.ValidateAsync(request, cancellationToken));

    /// <summary>The stored scope, unless it is built in or missing.</summary>
    private async Task<Result<ScopeDto>> FindChangeableAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (IsBuiltIn(name))
        {
            return Result.Failure<ScopeDto>(ScopeErrors.Reserved);
        }

        return await scopes.FindAsync(name, cancellationToken) is { } scope
            ? Result.Success(scope)
            : Result.Failure<ScopeDto>(ScopeErrors.NotFound);
    }
}
