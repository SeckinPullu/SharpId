using System.Buffers.Text;
using System.Security.Cryptography;
using FluentValidation;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using SharpId.Application.Common;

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

        var existing = await FindChangeableAsync(clientId, cancellationToken);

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
        var existing = await FindChangeableAsync(clientId, cancellationToken);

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
        ClientRequest request, string? secret, IReadOnlyCollection<string> upcomingScopes, CancellationToken cancellationToken)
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

    /// <summary>The client's own rules, then whether every scope it names exists or is about to.</summary>
    internal async Task<IReadOnlyList<Error>> ValidateAsync(
        ClientRequest request, IReadOnlyCollection<string> upcomingScopes, CancellationToken cancellationToken)
    {
        var errors = Validation.ToErrors(await validator.ValidateAsync(request, cancellationToken));

        if (errors.Count > 0)
        {
            return errors;
        }

        var stored = (request.Scopes ?? [])
            .Where(scope => !StandardScopes.All.Contains(scope) && !upcomingScopes.Contains(scope))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return stored.Count == 0 ? [] : [.. (await scopes.FindMissingAsync(stored, cancellationToken)).Select(ClientErrors.UnknownScope)];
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

    private static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));
}
