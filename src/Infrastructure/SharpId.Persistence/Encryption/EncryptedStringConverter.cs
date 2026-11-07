using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SharpId.Application.Abstractions.Security;

namespace SharpId.Persistence.Encryption;

internal sealed class EncryptedStringConverter(IFieldEncryptor encryptor, string context)
    : ValueConverter<string, string>(
        plaintext => encryptor.Encrypt(plaintext, context),
        ciphertext => encryptor.Decrypt(ciphertext, context));
