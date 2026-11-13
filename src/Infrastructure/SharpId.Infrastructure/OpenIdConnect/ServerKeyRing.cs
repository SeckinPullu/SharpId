using Microsoft.IdentityModel.Tokens;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>The server keys read from the database once, kept in memory for OpenIddict.</summary>
public sealed class ServerKeyRing
{
    private volatile Loaded? _loaded;

    /// <summary>False until the keys are read; until then SharpId answers nothing but health checks.</summary>
    public bool IsLoaded => _loaded is not null;

    internal SigningCredentials SigningCredentials => Current.Signing;

    internal EncryptingCredentials EncryptingCredentials => Current.Encrypting;

    private Loaded Current => _loaded ?? throw new InvalidOperationException("The server keys are not loaded yet.");

    internal void Load(SigningCredentials signing, EncryptingCredentials encrypting) => _loaded = new Loaded(signing, encrypting);

    private sealed record Loaded(SigningCredentials Signing, EncryptingCredentials Encrypting);
}
