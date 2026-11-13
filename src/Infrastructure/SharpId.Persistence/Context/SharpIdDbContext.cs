using Microsoft.EntityFrameworkCore;
using SharpId.Application.Abstractions.Security;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.Context;

public sealed class SharpIdDbContext(DbContextOptions<SharpIdDbContext> options, IFieldEncryptor fieldEncryptor)
    : DbContext(options), IFieldEncryptingDbContext
{
    public IFieldEncryptor FieldEncryptor { get; } = fieldEncryptor;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SharpIdDbContext).Assembly);
        modelBuilder.UseOpenIddict<Guid>();
        modelBuilder.ApplyFieldEncryption(FieldEncryptor);
    }
}
