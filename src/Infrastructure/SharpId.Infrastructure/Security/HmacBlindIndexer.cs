using System.Security.Cryptography;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Infrastructure.Security;

/// <summary>HMAC-SHA256 over <c>context | 0x00 | value</c> with the blind index key.</summary>
internal sealed class HmacBlindIndexer(DerivedKeys keys) : IBlindIndexer
{
    public string Compute(string value, string context) => Compute(keys.Current, Input(value, context));

    public IReadOnlyList<string> ComputeAll(string value, string context)
    {
        var input = Input(value, context);

        return [.. keys.All.Select(key => Compute(key, input))];
    }

    private static string Compute(DerivedKeys.Key key, byte[] input) =>
        Convert.ToBase64String(HMACSHA256.HashData(key.BlindIndexKey, input));

    private static byte[] Input(string value, string context)
    {
        ArgumentNullException.ThrowIfNull(value);
        var contextBytes = StrictText.EncodeContext(context);
        var valueBytes = StrictText.Encode(value);

        var input = new byte[contextBytes.Length + 1 + valueBytes.Length];
        contextBytes.CopyTo(input, 0);
        valueBytes.CopyTo(input, contextBytes.Length + 1);

        return input;
    }
}
