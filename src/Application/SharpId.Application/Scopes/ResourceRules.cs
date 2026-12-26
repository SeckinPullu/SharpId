using System.Text.RegularExpressions;
using SharpId.Application.Common;

namespace SharpId.Application.Scopes;

internal static class ResourceRules
{
    // Every request to the API carries the resource in its access token, and servers limit the size of headers.
    public const int MaxUrlLength = 500;

    /// <summary>True for a resource name, or for an API's URL, which only a loopback host may serve over HTTP.</summary>
    public static bool IsAllowed(string value, bool requireHttps) =>
        Regex.IsMatch(value, NameRules.ResourcePattern) || IsAllowedUrl(value, requireHttps);

    private static bool IsAllowedUrl(string value, bool requireHttps)
    {
        // Uri trims surrounding whitespace, which the stored value would keep and no request would match.
        if (value.Length > MaxUrlLength
            || value.Any(char.IsWhiteSpace)
            || !UriRules.TryParse(value, out var uri)
            || !uri.IsWellFormedOriginalString())
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps || (!requireHttps && UriRules.IsLoopbackHttp(uri));
    }
}
