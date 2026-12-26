using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace SharpId.Application.ClientMetadata;

/// <summary>Tells client IDs that are metadata URLs from registered ones, and which URLs are acceptable.</summary>
public static class ClientMetadataUrl
{
    /// <summary>The length of the client ID column.</summary>
    public const int MaxLength = 100;

    private const string Prefix = "https://";

    /// <summary>True for a client ID that names a metadata document, valid or not; no registered client can have one.</summary>
    public static bool IsMetadataUrl([NotNullWhen(true)] string? clientId) =>
        clientId?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    /// <summary>True for an https URL in canonical form that has a path and no query, fragment, user info or dot segments.</summary>
    public static bool TryParse(string? clientId, [NotNullWhen(true)] out Uri? url)
    {
        url = null;

        if (!IsMetadataUrl(clientId) || clientId.Length > MaxLength || !Ascii.IsValid(clientId)
            || !Uri.TryCreate(clientId, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        // Uri lowercases the host, drops the default port and resolves dot segments, and these two parts leave out
        // user info, query and fragment, so only a canonical URL without any of them survives the comparison.
        if (parsed.AbsolutePath == "/" || Prefix + parsed.Authority + parsed.AbsolutePath != clientId)
        {
            return false;
        }

        url = parsed;

        return true;
    }

    /// <summary>The authority that URLs of an allowlist entry have, or null when the entry is not a host or host:port.</summary>
    internal static string? AuthorityOf(string? entry)
    {
        const string defaultPort = ":443";

        if (entry is null || !Ascii.IsValid(entry) || !Uri.TryCreate(Prefix + entry + "/", UriKind.Absolute, out var parsed)
            || parsed.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || parsed.Port == 0)
        {
            return null;
        }

        return entry == parsed.Authority || entry == parsed.Authority + defaultPort ? parsed.Authority : null;
    }
}
