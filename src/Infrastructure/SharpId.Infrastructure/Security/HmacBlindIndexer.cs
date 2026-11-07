using System.Security.Cryptography;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>HMAC-SHA256 over <c>context | 0x00 | value</c> with the blind index key.</summary>
internal sealed class HmacBlindIndexer(DerivedKeys keys) : IBlindIndexer
{
    public string Compute(string value, string context)
    {
        ArgumentNullException.ThrowIfNull(value);
        var contextBytes = StrictText.EncodeContext(context);
        var valueBytes = StrictText.Encode(value);

        var input = new byte[contextBytes.Length + 1 + valueBytes.Length];
        contextBytes.CopyTo(input, 0);
        valueBytes.CopyTo(input, contextBytes.Length + 1);

        return Convert.ToBase64String(HMACSHA256.HashData(keys.BlindIndexKey, input));
    }
}
