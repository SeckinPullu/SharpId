using SharpId.Application.Abstractions.Security;

namespace SharpId.Persistence.Encryption;

/// <summary>A DbContext whose model encrypts personal data with <see cref="FieldEncryptor"/>.</summary>
public interface IFieldEncryptingDbContext
{
    IFieldEncryptor FieldEncryptor { get; }
}
