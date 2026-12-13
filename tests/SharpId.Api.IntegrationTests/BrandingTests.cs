using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using SharpId.Api.Hosting;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Options;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Branding is read from files and settings alone, so one database provider is enough.</summary>
public sealed class BrandingTests(PostgreSqlFixture database) : IDisposable
{
    private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>";
    private const string ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";

    private readonly string _directory = Directory.CreateTempSubdirectory("sharpid-branding-").FullName;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Pages_show_the_configured_logo_favicon_and_accent_colors()
    {
        await using var factory = await StartAsync(
            ("Branding:Name", "Acme ID"),
            ("Branding:LogoPath", File("logo.svg", Svg)),
            ("Branding:FaviconPath", File("favicon.png", [0x89, 0x50, 0x4e, 0x47])),
            ("Branding:AccentColor", "#123456"),
            ("Branding:AccentColorDark", "#abcdef"));
        using var browser = factory.CreateBrowser();

        var html = WebUtility.HtmlDecode(await browser.GetStringAsync("/account/login", Cancellation));
        var assets = Assets(factory);

        Assert.Contains($"<img class=\"logo\" src=\"{assets.Logo!.Url}\" alt=\"Acme ID\" />", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("class=\"logo\"", StringComparison.Ordinal) < html.IndexOf("<h1>", StringComparison.Ordinal));
        Assert.Contains("<h1>Sign in to Acme ID</h1>", html, StringComparison.Ordinal);
        Assert.Contains($"<link rel=\"icon\" type=\"image/png\" href=\"{assets.Favicon!.Url}\" />", html, StringComparison.Ordinal);
        Assert.Contains(
            "<style>:root{--accent:#123456}@media (prefers-color-scheme: dark){:root{--accent:#abcdef}}</style>",
            html,
            StringComparison.Ordinal);
        Assert.Matches("^/branding/logo\\?v=[0-9a-f]{16}$", assets.Logo.Url);
    }

    [Fact]
    public async Task The_dark_scheme_takes_the_light_accent_when_it_has_none()
    {
        await using var factory = await StartAsync(("Branding:AccentColor", "#123456"));
        using var browser = factory.CreateBrowser();

        var html = await browser.GetStringAsync("/account/login", Cancellation);

        Assert.Contains("<style>:root{--accent:#123456}@media (prefers-color-scheme: dark){:root{--accent:#123456}}</style>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_branding_settings_pages_have_no_logo_favicon_or_colors_and_the_files_are_not_found()
    {
        await using var factory = await StartAsync();
        using var browser = factory.CreateBrowser();

        var html = await browser.GetStringAsync("/account/login", Cancellation);
        using var logo = await browser.GetAsync("/branding/logo", Cancellation);
        using var favicon = await browser.GetAsync("/branding/favicon", Cancellation);

        Assert.DoesNotContain("<img", html, StringComparison.Ordinal);
        Assert.DoesNotContain("rel=\"icon\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<style>", html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, logo.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, favicon.StatusCode);
    }

    [Fact]
    public async Task The_logo_is_served_sandboxed_with_a_content_hash_etag_and_a_long_cache()
    {
        await using var factory = await StartAsync(("Branding:LogoPath", File("logo.svg", Svg)));
        using var browser = factory.CreateBrowser();
        var url = Assets(factory).Logo!.Url;

        using var response = await browser.GetAsync(url, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Svg, await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(TimeSpan.FromDays(365), response.Headers.CacheControl?.MaxAge);
        Assert.True(response.Headers.CacheControl?.Public);
        Assert.Equal($"\"{url[^16..]}\"", response.Headers.ETag?.Tag);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.IfNoneMatch.Add(response.Headers.ETag!);
        using var revalidated = await browser.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
        Assert.Empty(await revalidated.Content.ReadAsByteArrayAsync(Cancellation));
        Assert.Equal(TimeSpan.FromDays(365), revalidated.Headers.CacheControl?.MaxAge);
    }

    [Theory]
    [InlineData("/branding/logo")]
    [InlineData("/branding/logo?v=0000000000000000")]
    public async Task A_logo_url_without_the_current_version_is_revalidated_every_time(string path)
    {
        await using var factory = await StartAsync(("Branding:LogoPath", File("logo.svg", Svg)));
        using var browser = factory.CreateBrowser();
        var etag = Assets(factory).Logo!.ETag.Tag.ToString();

        using var response = await browser.GetAsync(path, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Null(response.Headers.CacheControl?.MaxAge);
        Assert.False(response.Headers.CacheControl?.Public);
        Assert.Equal(etag, response.Headers.ETag?.Tag);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
        using var revalidated = await browser.SendAsync(request, Cancellation);

        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
        Assert.True(revalidated.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task The_favicon_is_served_with_the_type_of_its_extension()
    {
        await using var factory = await StartAsync(("Branding:FaviconPath", File("favicon.ico", [0, 0, 1, 0])));
        using var browser = factory.CreateBrowser();

        using var response = await browser.GetAsync("/branding/favicon", Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/x-icon", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public void A_missing_file_stops_startup_naming_the_setting_only()
    {
        var path = Path.Combine(_directory, "secret-name.svg");

        var error = Assert.Throws<InvalidOperationException>(() => Load(new BrandingOptions { LogoPath = path }));

        Assert.Equal("Branding:LogoPath names a file that does not exist.", error.Message);
    }

    [Fact]
    public void A_file_over_512_kb_stops_startup()
    {
        var path = File("favicon.png", new byte[BrandingAssets.MaxBytes + 1]);

        var error = Assert.Throws<InvalidOperationException>(() => Load(new BrandingOptions { FaviconPath = path }));

        Assert.Equal("Branding:FaviconPath names a file larger than 512 KB.", error.Message);
    }

    [Fact]
    public void A_file_of_exactly_512_kb_loads()
    {
        var path = File("logo.png", new byte[BrandingAssets.MaxBytes]);

        Assert.Equal(BrandingAssets.MaxBytes, Load(new BrandingOptions { LogoPath = path }).Logo!.Content.Length);
    }

    [Theory]
    [InlineData("#ffff00", null, "AccentColor", "light")]
    [InlineData("#2557d6", "#1a1a40", "AccentColorDark", "dark")]
    [InlineData("#202020", null, "AccentColor", "dark")]
    public async Task An_accent_color_with_too_little_contrast_logs_a_warning(string light, string? dark, string setting, string scheme)
    {
        var logger = new ListLogger<BrandingAssets>();

        await new BrandingAssets(new BrandingOptions { AccentColor = light, AccentColorDark = dark }, logger).StartAsync(Cancellation);

        var warning = Assert.Single(logger.Entries, entry => entry.Message.Contains($"the {scheme} background", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains($"Branding:{setting}", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Readable_accent_colors_and_no_colors_log_nothing()
    {
        var readable = new ListLogger<BrandingAssets>();
        var unset = new ListLogger<BrandingAssets>();

        await new BrandingAssets(new BrandingOptions { AccentColor = "#2557d6", AccentColorDark = "#7aa2ff" }, readable).StartAsync(Cancellation);
        await new BrandingAssets(new BrandingOptions(), unset).StartAsync(Cancellation);

        Assert.Empty(readable.Entries);
        Assert.Empty(unset.Entries);
    }

    [Theory]
    [InlineData("#ffffff", "#000000", 21.0)]
    [InlineData("#ffffff", "#ffffff", 1.0)]
    [InlineData("#777777", "#ffffff", 4.48)]
    public void Contrast_follows_wcag(string first, string second, double expected) =>
        Assert.Equal(expected, BrandingAssets.ContrastRatio(first, second), precision: 2);

    private async Task<SharpIdFactory> StartAsync(params (string Key, string Value)[] settings) =>
        await StartAdminAsync(database, await database.CreateDatabaseAsync(), settings: settings);

    private static BrandingAssets Assets(SharpIdFactory factory) =>
        (BrandingAssets)factory.Services.GetService(typeof(BrandingAssets))!;

    private static BrandingAssets Load(BrandingOptions options) => new(options, new ListLogger<BrandingAssets>());

    private string File(string name, string content) => File(name, System.Text.Encoding.UTF8.GetBytes(content));

    private string File(string name, byte[] content)
    {
        var path = Path.Combine(_directory, name);
        System.IO.File.WriteAllBytes(path, content);

        return path;
    }
}
