using System.Text;

namespace SharpId.Infrastructure.Security;

/// <summary>UTF-8 that rejects invalid text, so distinct inputs never collapse to the same bytes.</summary>
internal static class StrictText
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static byte[] Encode(string value) => Utf8.GetBytes(value);

    public static string Decode(ReadOnlySpan<byte> bytes) => Utf8.GetString(bytes);

    public static byte[] EncodeContext(string context)
    {
        ArgumentException.ThrowIfNullOrEmpty(context);

        if (context.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Context must not contain a null character.", nameof(context));
        }

        return Encode(context);
    }
}
