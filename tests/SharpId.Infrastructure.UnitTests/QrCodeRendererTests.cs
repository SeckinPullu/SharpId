using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class QrCodeRendererTests
{
    private readonly QrCodeRenderer _renderer = new();

    [Fact]
    public void Renders_an_inline_svg_with_dark_modules_on_white()
    {
        var svg = _renderer.RenderSvg("otpauth://totp/Sharp%20Id:ada%40example.com?secret=SECRET&issuer=Sharp%20Id");

        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Contains("viewBox=", svg, StringComparison.Ordinal);
        Assert.Contains("#000000", svg, StringComparison.Ordinal);
        Assert.Contains("#ffffff", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void Renders_different_content_differently() =>
        Assert.NotEqual(_renderer.RenderSvg("one"), _renderer.RenderSvg("two"));

    [Fact]
    public void Rejects_empty_content() =>
        Assert.ThrowsAny<ArgumentException>(() => _renderer.RenderSvg(string.Empty));
}
