using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Configurations;

internal sealed class SecretRotationConfiguration : IEntityTypeConfiguration<SecretRotation>
{
    public void Configure(EntityTypeBuilder<SecretRotation> builder)
    {
        builder.ToTable("SecretRotations");
        builder.HasKey(rotation => rotation.Id);
        builder.Property(rotation => rotation.Id).ValueGeneratedNever();
        builder.Property(rotation => rotation.TargetKeyId).HasMaxLength(SecretRotation.KeyIdLength).IsFixedLength().IsRequired();
        builder.Property(rotation => rotation.EntityType).HasMaxLength(SecretRotation.MaxEntityTypeLength);
        builder.Property(rotation => rotation.CoveredKeyIds).HasMaxLength(SecretRotation.MaxCoveredKeyIdsLength);

        // A Guid as on job leases, which behaves the same on both providers.
        builder.Property(rotation => rotation.Version).IsConcurrencyToken();
    }
}
