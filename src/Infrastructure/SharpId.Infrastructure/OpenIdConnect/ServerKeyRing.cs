using Microsoft.IdentityModel.Tokens;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>The server keys OpenIddict uses, read from the database or mounted certificates and refreshed periodically.</summary>
public sealed class ServerKeyRing
{
    private readonly TaskCompletionSource _loadedOnce = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile Loaded? _loaded;

    /// <summary>False until the keys are read; until then SharpId answers nothing but health checks.</summary>
    public bool IsLoaded => _loaded is not null;

    /// <summary>Completes once the keys are first loaded.</summary>
    public Task WhenLoaded => _loadedOnce.Task;

    /// <summary>The signing credentials in use; the first signs and all of them appear in JWKS.</summary>
    internal IReadOnlyList<SigningCredentials> SigningCredentials => Current.Signing;

    /// <summary>The encryption credentials in use; the first encrypts and all of them decrypt.</summary>
    internal IReadOnlyList<EncryptingCredentials> EncryptingCredentials => Current.Encrypting;

    private Loaded Current => _loaded ?? throw new InvalidOperationException("The server keys are not loaded yet.");

    /// <summary>Replaces the credentials; true when they differ from the ones in use, by key and by order.</summary>
    internal bool Load(IReadOnlyList<SigningCredentials> signing, IReadOnlyList<EncryptingCredentials> encrypting)
    {
        if (signing.Count == 0 || encrypting.Count == 0)
        {
            throw new ArgumentException("At least one signing and one encryption credential are required.");
        }

        var loaded = new Loaded(signing, encrypting);
        var changed = _loaded?.Fingerprint != loaded.Fingerprint;

        if (changed)
        {
            _loaded = loaded;
        }

        _loadedOnce.TrySetResult();

        return changed;
    }

    private sealed record Loaded(IReadOnlyList<SigningCredentials> Signing, IReadOnlyList<EncryptingCredentials> Encrypting)
    {
        public string Fingerprint { get; } =
            string.Join(',', Signing.Select(credentials => credentials.Key.KeyId)) + ';'
            + string.Join(',', Encrypting.Select(credentials => credentials.Key.KeyId));
    }
}
