namespace SharpId.Application.Common;

/// <summary>RFC 4648 base32 without padding, the form authenticator secrets and recovery codes take.</summary>
public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int BitsPerCharacter = 5;

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var characters = new char[(data.Length * 8 + BitsPerCharacter - 1) / BitsPerCharacter];
        var buffer = 0;
        var bits = 0;
        var index = 0;

        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bits += 8;

            while (bits >= BitsPerCharacter)
            {
                bits -= BitsPerCharacter;
                characters[index++] = Alphabet[(buffer >> bits) & 31];
            }

            buffer &= (1 << bits) - 1;
        }

        if (bits > 0)
        {
            characters[index] = Alphabet[(buffer << (BitsPerCharacter - bits)) & 31];
        }

        return new string(characters);
    }

    /// <summary>False for a character outside the alphabet; case is ignored.</summary>
    public static bool TryDecode(string text, out byte[] data)
    {
        ArgumentNullException.ThrowIfNull(text);

        var bytes = new List<byte>(text.Length * BitsPerCharacter / 8);
        var buffer = 0;
        var bits = 0;

        foreach (var character in text)
        {
            var value = Alphabet.IndexOf(char.ToUpperInvariant(character), StringComparison.Ordinal);

            if (value < 0)
            {
                data = [];

                return false;
            }

            buffer = (buffer << BitsPerCharacter) | value;
            bits += BitsPerCharacter;

            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
                buffer &= (1 << bits) - 1;
            }
        }

        data = [.. bytes];

        return true;
    }
}
