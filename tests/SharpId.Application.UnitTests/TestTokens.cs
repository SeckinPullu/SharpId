using System.Security.Cryptography;
using System.Text;
using NSubstitute;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Application.UnitTests;

/// <summary>A token generator that hands out numbered tokens with real SHA-256 hashes.</summary>
internal static class TestTokens
{
    public static IUserTokenGenerator Generator()
    {
        var generator = Substitute.For<IUserTokenGenerator>();
        var issued = 0;
        generator.Generate().Returns(_ =>
        {
            var token = $"token-{Interlocked.Increment(ref issued)}";

            return new GeneratedUserToken(token, Hash(token));
        });
        generator.Hash(Arg.Any<string>()).Returns(call => Hash(call.Arg<string>()));

        return generator;
    }

    public static string Hash(string token) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
