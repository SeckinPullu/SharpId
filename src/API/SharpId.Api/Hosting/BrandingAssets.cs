using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;
using SharpId.Application.Options;

namespace SharpId.Api.Hosting;

/// <summary>The logo and favicon, read once at startup, and the warning about accent colors that are hard to read.</summary>
internal sealed class BrandingAssets : IHostedService
{
    public const int MaxBytes = 512 * 1024;

    // WCAG AA for normal text; the surfaces are the page backgrounds of site.css.
    private const double MinContrast = 4.5;
    private const string LightSurface = "#ffffff";
    private const string DarkSurface = "#14171c";

    private readonly BrandingOptions _options;
    private readonly ILogger<BrandingAssets> _logger;

    public BrandingAssets(BrandingOptions options, ILogger<BrandingAssets> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _logger = logger;
        Logo = Read(options.LogoPath, nameof(BrandingOptions.LogoPath), BrandingEndpoints.LogoPath);
        Favicon = Read(options.FaviconPath, nameof(BrandingOptions.FaviconPath), BrandingEndpoints.FaviconPath);
    }

    public BrandingAsset? Logo { get; }

    public BrandingAsset? Favicon { get; }

    /// <summary>The contrast ratio of two <c>#rrggbb</c> colors, as WCAG defines it.</summary>
    public static double ContrastRatio(string first, string second)
    {
        var (lighter, darker) = (Luminance(first), Luminance(second)) is var (a, b) && a >= b ? (a, b) : (b, a);

        return (lighter + 0.05) / (darker + 0.05);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        WarnAboutContrast(_options.AccentColor, nameof(BrandingOptions.AccentColor), LightSurface, "light");
        WarnAboutContrast(
            _options.EffectiveAccentColorDark,
            string.IsNullOrEmpty(_options.AccentColorDark) ? nameof(BrandingOptions.AccentColor) : nameof(BrandingOptions.AccentColorDark),
            DarkSurface,
            "dark");

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void WarnAboutContrast(string? color, string setting, string surface, string scheme)
    {
        if (string.IsNullOrEmpty(color) || ContrastRatio(color, surface) is var ratio && ratio >= MinContrast)
        {
            return;
        }

        _logger.LogWarning(
            "Branding:{Setting} {Color} has a contrast ratio of {Ratio}:1 against the {Scheme} background, below {MinContrast}:1, so links and buttons may be hard to read",
            setting,
            color,
            Math.Round(ratio, 2),
            scheme,
            MinContrast);
    }

    // Errors name the setting only, so neither the path nor the contents reach the output.
    private static BrandingAsset? Read(string? path, string setting, string url)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        byte[] content;

        try
        {
            var file = new FileInfo(path);

            if (!file.Exists)
            {
                throw new InvalidOperationException($"{BrandingOptions.SectionName}:{setting} names a file that does not exist.");
            }

            if (file.Length > MaxBytes)
            {
                throw new InvalidOperationException($"{BrandingOptions.SectionName}:{setting} names a file larger than {MaxBytes / 1024} KB.");
            }

            content = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException($"{BrandingOptions.SectionName}:{setting} names a file that cannot be read.");
        }

        if (content.Length > MaxBytes)
        {
            throw new InvalidOperationException($"{BrandingOptions.SectionName}:{setting} names a file larger than {MaxBytes / 1024} KB.");
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(content))[..16];

        return new BrandingAsset(content, ContentType(path), hash, new EntityTagHeaderValue($"\"{hash}\""), $"{url}?v={hash}");
    }

    private static string ContentType(string path) =>
        BrandingOptions.AssetContentType(path) ?? throw new InvalidOperationException($"Unsupported branding file type {Path.GetExtension(path)}.");

    private static double Luminance(string color)
    {
        static double Channel(string color, int index)
        {
            var value = int.Parse(color.AsSpan(1 + index * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;

            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color, 0) + 0.7152 * Channel(color, 1) + 0.0722 * Channel(color, 2);
    }
}

/// <summary>A branding file and the versioned URL pages reference it by.</summary>
internal sealed record BrandingAsset(byte[] Content, string ContentType, string Version, EntityTagHeaderValue ETag, string Url);
