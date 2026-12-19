using Microsoft.Extensions.Options;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Security;

/// <summary>Rejects previous secrets whose key id another configured secret already derives, since ciphertexts name their key by id.</summary>
internal sealed class KeyIdCollisionValidator : IValidateOptions<EncryptionOptions>
{
    public ValidateOptionsResult Validate(string? name, EncryptionOptions options)
    {
        if (string.IsNullOrEmpty(options.MasterSecret) || options.PreviousSecrets.Count == 0)
        {
            return ValidateOptionsResult.Skip;
        }

        var seen = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DerivedKeys.HexIdOf(options.MasterSecret)] = nameof(EncryptionOptions.MasterSecret),
        };
        var failures = new List<string>();

        for (var index = 0; index < options.PreviousSecrets.Count; index++)
        {
            var secret = options.PreviousSecrets[index];

            // Empty and equal secrets fail the options' own validation with a clearer message.
            if (string.IsNullOrEmpty(secret)
                || string.Equals(secret, options.MasterSecret, StringComparison.Ordinal)
                || options.PreviousSecrets.Take(index).Contains(secret, StringComparer.Ordinal))
            {
                continue;
            }

            var entry = $"{nameof(EncryptionOptions.PreviousSecrets)}:{index}";

            if (!seen.TryAdd(DerivedKeys.HexIdOf(secret), entry))
            {
                failures.Add($"{entry} derives the same key id as {seen[DerivedKeys.HexIdOf(secret)]}; generate another secret.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
