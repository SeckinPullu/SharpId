using System.Security.Cryptography;
using System.Text;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>HMAC-SHA256 over <c>context | 0x00 | value</c> with the blind index key.</summary>
internal sealed class HmacBlindIndexer(EncryptionKey key) : IBlindIndexer
{
    public string Compute(string value, string context)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrEmpty(context);

        if (context.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Context must not contain a null character.", nameof(context));
        }

        var contextBytes = Encoding.UTF8.GetBytes(context);
        var valueBytes = Encoding.UTF8.GetBytes(value);
        var input = new byte[contextBytes.Length + 1 + valueBytes.Length];
        contextBytes.CopyTo(input, 0);
        valueBytes.CopyTo(input, contextBytes.Length + 1);

        return Convert.ToBase64String(HMACSHA256.HashData(key.BlindIndexKeyBytes, input));
    }
}
