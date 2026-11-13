using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.Configurations;

internal sealed class ServerKeyConfiguration : IEntityTypeConfiguration<ServerKey>
{
    private const int MaxPurposeLength = 16;

    public void Configure(EntityTypeBuilder<ServerKey> builder)
    {
        builder.ToTable("ServerKeys");
        builder.HasKey(key => key.Id);
        builder.Property(key => key.Id).ValueGeneratedNever();
        builder.Property(key => key.Purpose).HasConversion<string>().HasMaxLength(MaxPurposeLength);
        builder.Property(key => key.Algorithm).HasMaxLength(ServerKey.MaxAlgorithmLength).IsRequired();
        builder.Property(key => key.Material).IsRequired().IsEncrypted("ServerKey.Material");

        // Replicas starting together race to create the first key; this lets exactly one win.
        builder.HasIndex(key => new { key.Purpose, key.Generation }).IsUnique();
    }
}
