using Microsoft.Extensions.Logging;
using SharpId.Application.Clients;
using SharpId.Application.Common;
using SharpId.Application.Options;
using SharpId.Application.Scopes;

namespace SharpId.Application.Bootstrap;

/// <summary>Creates the admin client and the declared clients and scopes that are missing, and syncs the admin secret.</summary>
public sealed class BootstrapService(
    BootstrapOptions options,
    ClientService clientService,
    ScopeService scopeService,
    ILogger<BootstrapService> logger)
{
    /// <summary>False when nothing is configured, so startup leaves the database alone.</summary>
    public bool HasWork => options.AdminApiEnabled || options.Clients.Count > 0 || options.Scopes.Count > 0;

    /// <summary>Checks every declaration before writing anything, and throws when one breaks the rules.</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        // Declared clients may use declared scopes, which exist only once the bootstrap writes them.
        IReadOnlyCollection<ScopeRequest> upcomingScopes = [.. options.Scopes];

        await ThrowIfInvalidAsync(upcomingScopes, cancellationToken);

        if (options.AdminApiEnabled)
        {
            await clientService.EnsureAdminClientAsync(options.AdminClientSecret!, cancellationToken);
        }

        foreach (var scope in options.Scopes)
        {
            LogDeclared("Scope", scope.Name!, Created(await scopeService.CreateAsync(scope, cancellationToken), ScopeErrors.Exists));
        }

        foreach (var client in options.Clients)
        {
            // Creating validates again, and a scope that became user-only would fail a stored client there.
            var created = !await clientService.ExistsAsync(client.ClientId!, cancellationToken)
                && Created(await clientService.CreateAsync(client, client.ClientSecret, upcomingScopes, cancellationToken), ClientErrors.Exists);

            LogDeclared("Client", client.ClientId!, created);
        }
    }

    private async Task ThrowIfInvalidAsync(IReadOnlyCollection<ScopeRequest> upcomingScopes, CancellationToken cancellationToken)
    {
        var problems = new List<string>();

        for (var index = 0; index < options.Scopes.Count; index++)
        {
            problems.AddRange(Describe("Scopes", index, await scopeService.ValidateAsync(options.Scopes[index], cancellationToken)));
        }

        for (var index = 0; index < options.Clients.Count; index++)
        {
            problems.AddRange(Describe(
                "Clients", index, await clientService.ValidateDeclaredAsync(options.Clients[index], upcomingScopes, cancellationToken)));
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The bootstrap configuration is invalid: " + string.Join(" ", problems));
        }
    }

    // Validation already passed, so the only failure left is an entry that exists.
    private static bool Created(Result result, Error exists)
    {
        if (result.IsSuccess)
        {
            return true;
        }

        return result.Errors.SequenceEqual([exists])
            ? false
            : throw new InvalidOperationException("The bootstrap could not create an entry: " + result.Errors[0].Message);
    }

    private void LogDeclared(string kind, string name, bool created)
    {
        if (created)
        {
            logger.LogInformation("{Kind} {Name} created from the bootstrap configuration", kind, name);
        }
        else
        {
            logger.LogInformation("{Kind} {Name} already exists and is left untouched", kind, name);
        }
    }

    private static IEnumerable<string> Describe(string section, int index, IEnumerable<Error> errors) =>
        errors.Select(error => $"{BootstrapOptions.SectionName}:{section}:{index}:{error.Field} {error.Message}");
}
