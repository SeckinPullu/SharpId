using SharpId.Application.Abstractions.Security;

namespace SharpId.Application.Services;

internal sealed class ManualEncryptionService(IFieldEncryptor encryptor)
{
    public string Protect(string value) => encryptor.Encrypt(value, "User.Email");
}
