namespace SharpId.Application.Clients;

internal static class RedirectUriRules
{
    /// <summary>True for an absolute URI without a fragment whose scheme the design allows.</summary>
    public static bool IsAllowed(string? value, bool requireHttps)
    {
        // HTTPS, HTTP on a loopback host, or a private-use scheme as RFC 8252 describes for native apps;
        // other HTTP addresses only while HTTPS is not required.
        if (string.IsNullOrWhiteSpace(value) || value.Contains('#', StringComparison.Ordinal)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            return uri.IsLoopback || !requireHttps;
        }

        // A private-use scheme is a reversed domain name, which keeps out javascript:, data: and file:.
        return uri.Scheme.Contains('.', StringComparison.Ordinal);
    }
}
