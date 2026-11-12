using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).ValueGeneratedNever();
        builder.Property(user => user.Email).IsRequired().IsEncrypted("User.Email");
        builder.HasBlindIndex(user => user.Email, "User.Email", BlindIndexNormalization.Email).IsUnique();
        builder.Property(user => user.FirstName).IsEncrypted("User.FirstName");
        builder.Property(user => user.LastName).IsEncrypted("User.LastName");
        builder.Property(user => user.PhoneNumber).IsEncrypted("User.PhoneNumber");
        builder.Property(user => user.PasswordHash).IsRequired();
    }
}
