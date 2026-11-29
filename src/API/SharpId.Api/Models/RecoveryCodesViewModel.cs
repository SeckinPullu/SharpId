namespace SharpId.Api.Models;

/// <summary>Recovery codes, shown in one response and never again.</summary>
public sealed class RecoveryCodesViewModel
{
    public required string Heading { get; init; }

    public required IReadOnlyList<string> Codes { get; init; }
}
