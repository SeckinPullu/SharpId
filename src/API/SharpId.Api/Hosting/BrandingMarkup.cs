using System.Text;
using System.Text.Encodings.Web;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>The branding parts of a page, shared by the layout and the pages written outside MVC.</summary>
internal static class BrandingMarkup
{
    /// <summary>The favicon link and the accent colors, each only when configured.</summary>
    public static string Head(BrandingOptions branding, BrandingAssets assets)
    {
        ArgumentNullException.ThrowIfNull(branding);
        ArgumentNullException.ThrowIfNull(assets);

        var html = new StringBuilder();

        if (assets.Favicon is { } favicon)
        {
            html.Append($"<link rel=\"icon\" type=\"{Encode(favicon.ContentType)}\" href=\"{Encode(favicon.Url)}\" />");
        }

        var light = CssColor(branding.AccentColor);
        var dark = CssColor(branding.EffectiveAccentColorDark);

        if (light is not null || dark is not null)
        {
            html.Append("<style>");

            if (light is not null)
            {
                html.Append($":root{{--accent:{light}}}");
            }

            if (dark is not null)
            {
                html.Append($"@media (prefers-color-scheme: dark){{:root{{--accent:{dark}}}}}");
            }

            html.Append("</style>");
        }

        return html.ToString();
    }

    /// <summary>The logo above the page heading, named for screen readers by the product name.</summary>
    public static string Logo(BrandingOptions branding, BrandingAssets assets)
    {
        ArgumentNullException.ThrowIfNull(branding);
        ArgumentNullException.ThrowIfNull(assets);

        return assets.Logo is { } logo ? $"<img class=\"logo\" src=\"{Encode(logo.Url)}\" alt=\"{Encode(branding.Name)}\" />" : string.Empty;
    }

    // A style element takes no HTML entities, so instead of encoding, only a #rrggbb color, which options validation also demands, gets in.
    private static string? CssColor(string? value) => BrandingOptions.IsHexColor(value) ? value : null;

    private static string Encode(string value) => HtmlEncoder.Default.Encode(value);
}
