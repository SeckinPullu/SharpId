using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using SharpId.Application.Authorization;
using SharpId.Application.ClientMetadata;
using SharpId.Application.Common;

namespace SharpId.Application.Options;

/// <summary>Which clients may sign users in through a metadata document instead of a registration.</summary>
public sealed class ClientMetadataOptions : IValidatableObject
{
    public const string SectionName = "ClientMetadata";

    public bool Enabled { get; set; }

    /// <summary>Hosts a client_id URL may name, as host for port 443 or host:port.</summary>
    public IList<string> AllowedHosts { get; } = [];

    /// <summary>Scopes metadata clients may request besides offline_access.</summary>
    public IList<string> AllowedScopes { get; } = [];

    /// <summary>True when the URL's host and port are on the list, compared exactly.</summary>
    public bool AllowsHost(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);

        return AllowedHosts.Any(entry => ClientMetadataUrl.AuthorityOf(entry) == url.Authority);
    }

    /// <summary>True for a scope a metadata client may request now.</summary>
    public bool AllowsScope(string scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return !IsReserved(scope)
            && (scope == StandardScopes.OfflineAccess || AllowedScopes.Contains(scope, StringComparer.Ordinal));
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Enabled && AllowedHosts.Count == 0)
        {
            yield return new ValidationResult("AllowedHosts needs at least one host while Enabled is true.", [nameof(AllowedHosts)]);
        }

        foreach (var host in AllowedHosts.Where(host => ClientMetadataUrl.AuthorityOf(host) is null))
        {
            yield return new ValidationResult(
                $"AllowedHosts entry '{host}' is not a lowercase host such as client.example.com or client.example.com:8443.",
                [nameof(AllowedHosts)]);
        }

        foreach (var scope in AllowedScopes)
        {
            if (scope is null || !Regex.IsMatch(scope, NameRules.ScopePattern))
            {
                yield return new ValidationResult($"AllowedScopes entry '{scope}' is not a scope name.", [nameof(AllowedScopes)]);
            }
            else if (IsReserved(scope))
            {
                yield return new ValidationResult(
                    $"AllowedScopes entry '{scope}' is reserved; metadata clients never get {AdminApi.ReservedScopePrefix}* scopes.",
                    [nameof(AllowedScopes)]);
            }
        }
    }

    private static bool IsReserved(string scope) => scope.StartsWith(AdminApi.ReservedScopePrefix, StringComparison.OrdinalIgnoreCase);
}
