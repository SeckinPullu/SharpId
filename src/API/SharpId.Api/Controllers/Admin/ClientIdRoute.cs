using Microsoft.AspNetCore.Http.Features;
using SharpId.Application.ClientMetadata;

namespace SharpId.Api.Controllers.Admin;

/// <summary>Reads client IDs from the route, where a metadata client's URL is one encoded segment.</summary>
internal static class ClientIdRoute
{
    /// <summary>The client ID behind a route value, which stays as it is unless its segment encodes a metadata URL.</summary>
    public static string Decode(HttpContext context, string id)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(id);

        // Registered IDs never contain a percent sign, and ASP.NET Core leaves only an encoded slash in a route value.
        if (!id.Contains("%2F", StringComparison.OrdinalIgnoreCase))
        {
            return id;
        }

        var target = context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget;

        // It decodes %25 though, so the route value cannot tell an encoded slash from one the URL itself escapes. Only the raw
        // segment can, and only the in-memory test server has none.
        var decoded = string.IsNullOrEmpty(target)
            ? id.Replace("%2F", "/", StringComparison.OrdinalIgnoreCase)
            : target.Split('?')[0].Split('/').Select(Uri.UnescapeDataString).FirstOrDefault(ClientMetadataUrl.IsMetadataUrl);

        return ClientMetadataUrl.IsMetadataUrl(decoded) ? decoded : id;
    }
}
