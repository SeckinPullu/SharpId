using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Configurations;

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public const int NameMaxLength = 64;
    public const int DescriptionMaxLength = 1000;

    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles");
        builder.HasKey(role => role.Id);
        builder.Property(role => role.Id).ValueGeneratedNever();
        builder.Property(role => role.Name).IsRequired().HasMaxLength(NameMaxLength);
        builder.HasIndex(role => role.Name).IsUnique();
        builder.Property(role => role.Description).HasMaxLength(DescriptionMaxLength);
    }
}
