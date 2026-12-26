using System.Diagnostics.CodeAnalysis;

namespace SharpId.Application.Common;

/// <summary>What the URIs of clients and scopes have in common.</summary>
internal static class UriRules
{
    /// <summary>True for an absolute URI without a fragment, not even an empty one.</summary>
    public static bool TryParse(string? value, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;

        return !string.IsNullOrWhiteSpace(value)
            && !value.Contains('#', StringComparison.Ordinal)
            && Uri.TryCreate(value, UriKind.Absolute, out uri);
    }

    /// <summary>True for an address that never leaves the machine, where HTTP can be safe.</summary>
    public static bool IsLoopbackHttp(Uri uri) => uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
}
