using QRCoder;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>Draws QR codes as dark modules on white, which scanners need whatever the page's color scheme.</summary>
internal sealed class QrCodeRenderer : IQrCodeRenderer
{
    private const int ViewBoxSize = 256;

    public string RenderSvg(string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(content);

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);

        return new SvgQRCode(data).GetGraphic(ViewBoxSize, "#000000", "#ffffff", drawQuietZones: true, SvgQRCode.SizingMode.ViewBoxAttribute);
    }
}
