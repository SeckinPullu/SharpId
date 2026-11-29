namespace SharpId.Application.Abstractions.Security;

/// <summary>Draws text as a QR code.</summary>
public interface IQrCodeRenderer
{
    /// <summary>An inline SVG element of the code.</summary>
    string RenderSvg(string content);
}
