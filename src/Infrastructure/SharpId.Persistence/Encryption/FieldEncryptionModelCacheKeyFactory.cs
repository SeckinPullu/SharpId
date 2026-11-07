using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace SharpId.Persistence.Encryption;

internal sealed class FieldEncryptionModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        context is IFieldEncryptingDbContext encrypting
            ? (context.GetType(), encrypting.FieldEncryptor, designTime)
            : (context.GetType(), designTime);
}
