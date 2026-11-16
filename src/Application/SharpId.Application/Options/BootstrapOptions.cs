using System.ComponentModel.DataAnnotations;
using System.Text;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Clients;
using SharpId.Application.Scopes;

namespace SharpId.Application.Options;

/// <summary>What exists from the first start: the admin client, declared clients and declared scopes.</summary>
public sealed class BootstrapOptions : IValidatableObject
{
    public const string SectionName = "Bootstrap";
    public const int MinSecretLength = 32;

    /// <summary>The admin client's secret; without it the Admin API is disabled.</summary>
    public string? AdminClientSecret { get; set; }

    public IList<DeclaredClient> Clients { get; } = [];

    /// <summary>Scopes created when missing and left untouched when present.</summary>
    public IList<ScopeRequest> Scopes { get; } = [];

    public bool AdminApiEnabled => !string.IsNullOrEmpty(AdminClientSecret);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AdminApiEnabled && AdminClientSecret!.Length < MinSecretLength)
        {
            yield return new ValidationResult(
                $"AdminClientSecret must be at least {MinSecretLength} characters long.", [nameof(AdminClientSecret)]);
        }

        for (var index = 0; index < Clients.Count; index++)
        {
            if (Clients[index]?.SecretError() is { } problem)
            {
                yield return new ValidationResult($"Clients:{index} {problem}", [nameof(Clients)]);
            }
        }
    }
}

/// <summary>A client created when missing and left untouched when present, with the secret the configuration gives it.</summary>
public sealed record DeclaredClient : ClientRequest
{
    public string? ClientSecret { get; init; }

    // Leaves the secret out of ToString, so it never reaches a log or an exception message.
    protected override bool PrintMembers(StringBuilder builder) => base.PrintMembers(builder);

    /// <summary>What is wrong with the secret for the client's type, or null when it fits.</summary>
    public string? SecretError() => (Type, string.IsNullOrEmpty(ClientSecret)) switch
    {
        (ClientType.Public, false) => "is public, so it has no ClientSecret.",
        (ClientType.Confidential, true) => "is confidential and needs a ClientSecret.",
        (ClientType.Confidential, false) when ClientSecret!.Length < BootstrapOptions.MinSecretLength =>
            $"needs a ClientSecret of at least {BootstrapOptions.MinSecretLength} characters.",
        _ => null,
    };
}
