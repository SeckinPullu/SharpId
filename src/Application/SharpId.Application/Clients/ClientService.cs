using System.Buffers.Text;
using System.Security.Cryptography;
using FluentValidation;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Scopes;

namespace SharpId.Application.Clients;

/// <summary>Manages clients for the Admin API and the bootstrap; the admin client can be read but never changed here.</summary>
public sealed class ClientService(
    IClientRegistry clients,
    IScopeRegistry scopes,
    IValidator<ClientRequest> validator,
    ILogger<ClientService> logger)
{
    private const int SecretBytes = 32;

    private static readonly ClientDto AdminClient = new()
    {
        ClientId = AdminApi.ClientId,
        DisplayName = AdminApi.ClientDisplayName,
        Type = ClientType.Confidential,
        ConsentType = ConsentType.Explicit,
        GrantTypes = [GrantTypes.ClientCredentials],
        Scopes = [AdminApi.Scope],
    };

    public async Task<Result<Page<ClientDto>>> ListAsync(PageRequest page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(page);

        return page.Validate() is { Count: > 0 } errors
            ? Result.Failure<Page<ClientDto>>(errors)
            : Result.Success(await clients.ListAsync(page, cancellationToken));
    }

    public async Task<Result<ClientDto>> GetAsync(string clientId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clientId);

        return await clients.FindAsync(clientId, cancellationToken) is { } client
            ? Result.Success(client)
            : Result.Failure<ClientDto>(ClientErrors.NotFound);
    }

    /// <summary>Creates the client and, for a confidential one, the secret it is shown this once.</summary>
    public Task<Result<ClientCreatedDto>> CreateAsync(ClientRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return CreateAsync(request, request.Type == ClientType.Confidential ? NewSecret() : null, [], cancellationToken);
    }

    /// <summary>Replaces the client's settings; its ID, type and secret stay.</summary>
    public async Task<Result<ClientDto>> UpdateAsync(string clientId, ClientRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var existing = await FindEditableAsync(clientId, cancellationToken);

        if (!existing.IsSuccess)
        {
            return existing;
        }

        if (request.ClientId is not null && request.ClientId != clientId)
        {
            return Result.Failure<ClientDto>(ClientErrors.ClientIdChanged);
        }

        if (request.Type is { } type && type != existing.Value.Type)
        {
            return Result.Failure<ClientDto>(ClientErrors.TypeChanged);
        }

        var replacement = request with { ClientId = clientId };

        if (await ValidateAsync(replacement, [], cancellationToken) is { Count: > 0 } errors)
        {
            return Result.Failure<ClientDto>(errors);
        }

        var client = replacement.ToDto();

        return await clients.UpdateAsync(client, cancellationToken)
            ? Result.Success(client)
            : Result.Failure<ClientDto>(ClientErrors.NotFound);
    }

    /// <summary>Replaces a confidential client's secret, which takes effect at once.</summary>
    public async Task<Result<ClientSecretDto>> RotateSecretAsync(string clientId, CancellationToken cancellationToken = default)
    {
        var existing = await FindEditableAsync(clientId, cancellationToken);

        if (!existing.IsSuccess)
        {
            return Result.Failure<ClientSecretDto>(existing.Errors);
        }

        if (existing.Value.Type != ClientType.Confidential)
        {
            return Result.Failure<ClientSecretDto>(ClientErrors.PublicHasNoSecret);
        }

        var secret = NewSecret();

        return await clients.SetSecretAsync(clientId, secret, cancellationToken)
            ? Result.Success(new ClientSecretDto(clientId, secret))
            : Result.Failure<ClientSecretDto>(ClientErrors.NotFound);
    }

    public async Task<Result> DeleteAsync(string clientId, CancellationToken cancellationToken = default)
    {
        var existing = await FindChangeableAsync(clientId, cancellationToken);

        if (!existing.IsSuccess)
        {
            return existing;
        }

        return await clients.DeleteAsync(clientId, cancellationToken) ? Result.Success() : Result.Failure(ClientErrors.NotFound);
    }

    /// <summary>Creates the admin client when missing and replaces its secret when the configured one differs.</summary>
    internal async Task EnsureAdminClientAsync(string secret, CancellationToken cancellationToken)
    {
        if (await clients.TryCreateAsync(AdminClient, secret, cancellationToken))
        {
            logger.LogInformation("Client {ClientId} created", AdminClient.ClientId);

            return;
        }

        // The setting is the source of truth, so changing it rotates the secret.
        if (!await clients.HasSecretAsync(AdminClient.ClientId, secret, cancellationToken))
        {
            await clients.SetSecretAsync(AdminClient.ClientId, secret, cancellationToken);
            logger.LogInformation("Client {ClientId} secret replaced with the configured one", AdminClient.ClientId);
        }
    }

    /// <summary>The one create path, for a generated secret or one the configuration gives.</summary>
    internal async Task<Result<ClientCreatedDto>> CreateAsync(
        ClientRequest request, string? secret, IReadOnlyCollection<ScopeRequest> upcomingScopes, CancellationToken cancellationToken)
    {
        if (await ValidateAsync(request, upcomingScopes, cancellationToken) is { Count: > 0 } errors)
        {
            return Result.Failure<ClientCreatedDto>(errors);
        }

        var client = request.ToDto();

        return await clients.TryCreateAsync(client, secret, cancellationToken)
            ? Result.Success(new ClientCreatedDto(client, secret))
            : Result.Failure<ClientCreatedDto>(ClientErrors.Exists);
    }

    /// <summary>The client's own rules, then whether every scope it names exists or is about to, and fits its grants.</summary>
    internal async Task<IReadOnlyList<Error>> ValidateAsync(
        ClientRequest request, IReadOnlyCollection<ScopeRequest> upcomingScopes, CancellationToken cancellationToken)
    {
        var (errors, userOnly) = await CheckAsync(request, upcomingScopes, cancellationToken);

        return userOnly.Count > 0 ? [.. errors, ClientErrors.UserOnlyScopes(userOnly)] : errors;
    }

    /// <summary>The same rules for a declared client, where user-only scopes give only a warning when the client already exists.</summary>
    internal async Task<IReadOnlyList<Error>> ValidateDeclaredAsync(
        ClientRequest request, IReadOnlyCollection<ScopeRequest> upcomingScopes, CancellationToken cancellationToken)
    {
        var (errors, userOnly) = await CheckAsync(request, upcomingScopes, cancellationToken);

        if (userOnly.Count == 0)
        {
            return errors;
        }

        if (!await ExistsAsync(request.ClientId!, cancellationToken))
        {
            return [.. errors, ClientErrors.UserOnlyScopes(userOnly)];
        }

        // An admin may make a scope user-only at any time, which must not keep the server from starting.
        logger.LogWarning(
            "Declared client {ClientId} has client credentials alone, which cannot request the user-only scopes {Scopes}; it already exists and is left untouched",
            request.ClientId,
            string.Join(", ", userOnly));

        return errors;
    }

    internal async Task<bool> ExistsAsync(string clientId, CancellationToken cancellationToken) =>
        await clients.FindAsync(clientId, cancellationToken) is not null;

    /// <summary>The broken rules, and apart from them the user-only scopes no user could grant the client.</summary>
    private async Task<(IReadOnlyList<Error> Errors, IReadOnlyList<string> UserOnlyScopes)> CheckAsync(
        ClientRequest request, IReadOnlyCollection<ScopeRequest> upcomingScopes, CancellationToken cancellationToken)
    {
        var errors = Validation.ToErrors(await validator.ValidateAsync(request, cancellationToken));

        if (errors.Count > 0)
        {
            return (errors, []);
        }

        var names = (request.Scopes ?? []).Except(StandardScopes.All, StringComparer.Ordinal).ToList();

        if (names.Count == 0)
        {
            return ([], []);
        }

        var stored = await scopes.FindManyAsync(names, cancellationToken);
        var unknown = new List<Error>();
        var userOnly = new List<string>();

        foreach (var name in names)
        {
            // The bootstrap leaves a stored scope as it is, so the stored flag wins over a declared one.
            var flag = stored.FirstOrDefault(scope => scope.Name == name)?.UserOnly
                ?? upcomingScopes.FirstOrDefault(scope => scope.Name == name)?.UserOnly;

            if (flag is null)
            {
                unknown.Add(ClientErrors.UnknownScope(name));
            }
            else if (flag.Value)
            {
                userOnly.Add(name);
            }
        }

        return (unknown, request.GrantTypes?.Contains(GrantTypes.AuthorizationCode) == true ? [] : userOnly);
    }

    /// <summary>The stored client, unless it is the admin client or missing.</summary>
    private async Task<Result<ClientDto>> FindChangeableAsync(string clientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clientId);

        if (clientId == AdminApi.ClientId)
        {
            return Result.Failure<ClientDto>(ClientErrors.Reserved);
        }

        return await GetAsync(clientId, cancellationToken);
    }

    /// <summary>A changeable client whose settings SharpId owns, which those of a metadata client are not.</summary>
    private async Task<Result<ClientDto>> FindEditableAsync(string clientId, CancellationToken cancellationToken)
    {
        var existing = await FindChangeableAsync(clientId, cancellationToken);

        return existing.IsSuccess && existing.Value.MetadataClient ? Result.Failure<ClientDto>(ClientErrors.FromMetadata) : existing;
    }

    private static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));
}
