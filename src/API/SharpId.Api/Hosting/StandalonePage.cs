using System.Globalization;
using System.Text.Encodings.Web;
using Microsoft.Net.Http.Headers;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>Writes a page in the layout of the login UI where no MVC action runs.</summary>
internal static class StandalonePage
{
    /// <summary>Writes the page with the status code set before; every text is encoded here.</summary>
    public static async Task WriteAsync(HttpContext context, string title, string text, string? hint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var branding = context.RequestServices.GetRequiredService<BrandingOptions>();
        var assets = context.RequestServices.GetRequiredService<BrandingAssets>();
        var culture = CultureInfo.CurrentUICulture.Name;
        var details = string.IsNullOrEmpty(hint) ? string.Empty : $"<p class=\"hint\">{Encode(hint)}</p>";
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.Append(HeaderNames.Vary, HeaderNames.AcceptLanguage);
        context.Response.Headers.ContentLanguage = culture;
        await context.Response.WriteAsync(
            $"""
            <!DOCTYPE html>
            <html lang="{Encode(culture)}">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1" />
                <title>{Encode(title)} - {Encode(branding.Name)}</title>
                <link rel="stylesheet" href="/css/site.css" />
                {BrandingMarkup.Head(branding, assets)}
            </head>
            <body>
                <main>
                    {BrandingMarkup.Logo(branding, assets)}
                    <h1>{Encode(title)}</h1>
                    <p>{Encode(text)}</p>
                    {details}
                </main>
            </body>
            </html>
            """,
            cancellationToken);
    }

    private static string Encode(string value) => HtmlEncoder.Default.Encode(value);
}
