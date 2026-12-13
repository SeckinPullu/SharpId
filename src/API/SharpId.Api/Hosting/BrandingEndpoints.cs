namespace SharpId.Api.Hosting;

/// <summary>Serves the configured logo and favicon, which never run as a document even if one holds script.</summary>
internal static class BrandingEndpoints
{
    public const string LogoPath = "/branding/logo";
    public const string FaviconPath = "/branding/favicon";

    // Pages reference a URL versioned by the content hash, so a changed file is a new URL. Any other URL may name a file that changes, so it is revalidated.
    private const string VersionedCacheControl = "public, max-age=31536000, immutable";
    private const string UnversionedCacheControl = "no-cache";
    private const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";

    public static IEndpointRouteBuilder MapBranding(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(LogoPath, (HttpContext context, BrandingAssets assets) => Serve(context, assets.Logo)).ExcludeFromDescription();
        endpoints.MapGet(FaviconPath, (HttpContext context, BrandingAssets assets) => Serve(context, assets.Favicon)).ExcludeFromDescription();

        return endpoints;
    }

    private static IResult Serve(HttpContext context, BrandingAsset? asset)
    {
        if (asset is null)
        {
            return Results.NotFound();
        }

        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = context.Request.Query["v"] == asset.Version ? VersionedCacheControl : UnversionedCacheControl;

        return Results.File(asset.Content, asset.ContentType, entityTag: asset.ETag);
    }
}
