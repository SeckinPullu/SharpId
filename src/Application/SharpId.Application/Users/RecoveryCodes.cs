using System.Security.Cryptography;
using System.Text;
using SharpId.Application.Common;

namespace SharpId.Application.Users;

/// <summary>Makes, shows and hashes recovery codes: 80 random bits as 16 base32 characters.</summary>
internal static class RecoveryCodes
{
    public const int Count = 10;

    private const int Bytes = 10;
    private const int Length = 16;
    private const int GroupLength = 4;

    /// <summary>New codes in their shown form, <c>xxxx-xxxx-xxxx-xxxx</c>, and the hashes to store.</summary>
    public static GeneratedRecoveryCodes Generate()
    {
        var canonical = Enumerable.Range(0, Count).Select(_ => Base32.Encode(RandomNumberGenerator.GetBytes(Bytes))).ToList();

        return new([.. canonical.Select(Format)], [.. canonical.Select(Hash)]);
    }

    public static string Format(string canonical) =>
        string.Join('-', Enumerable.Range(0, canonical.Length / GroupLength)
            .Select(group => canonical.Substring(group * GroupLength, GroupLength).ToLowerInvariant()));

    /// <summary>The code without dashes and spaces and in capitals, or null when it cannot be a recovery code.</summary>
    public static string? Normalize(string? input)
    {
        if (input is null)
        {
            return null;
        }

        var canonical = new string([.. input.Where(character => character is not ('-' or ' ') && !char.IsWhiteSpace(character))])
            .ToUpperInvariant();

        return canonical.Length == Length && Base32.TryDecode(canonical, out _) ? canonical : null;
    }

    // 80 random bits cannot be guessed from their hash, so no key is needed and the hash survives secret rotation (ADR-0009).
    public static string Hash(string canonical) => Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(canonical)));
}

/// <summary>Recovery codes as the user sees them once, and as they are stored.</summary>
internal sealed record GeneratedRecoveryCodes(IReadOnlyList<string> Codes, IReadOnlyList<string> Hashes)
{
    public override string ToString() => nameof(GeneratedRecoveryCodes);
}
