using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;
using SharpId.Persistence.Encryption;

namespace SharpId.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    // Contexts are part of every stored ciphertext and blind index, so they never change.
    private const string EmailContext = "User.Email";

    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");
        builder.HasKey(user => user.Id);
        builder.Property(user => user.Id).ValueGeneratedNever();
        builder.Property(user => user.Email).IsRequired().IsEncrypted(EmailContext);
        builder.HasBlindIndex(user => user.Email, EmailContext, BlindIndexNormalization.Email).IsUnique();
        builder.Property(user => user.FirstName).IsEncrypted("User.FirstName");
        builder.Property(user => user.LastName).IsEncrypted("User.LastName");
        builder.Property(user => user.PhoneNumber).IsEncrypted("User.PhoneNumber");
        builder.Property(user => user.PasswordHash);

        // The base32 secret is personal data like the other encrypted values; the context never changes.
        builder.Property(user => user.TotpSecret).IsEncrypted("User.TotpSecret");
        builder.Property(user => user.LastTotpStep);

        // Compared on every authorize request; never cached, and not personal data.
        builder.Property(user => user.SecurityStamp).IsRequired().HasMaxLength(User.SecurityStampMaxLength);

        // A Guid as on job leases, which behaves the same on both providers; see ADR-0008.
        builder.Property(user => user.Version).IsConcurrencyToken();

        // Deleting either side deletes the assignment, so a deleted role leaves every user at once.
        builder.HasMany(user => user.Roles).WithMany().UsingEntity(
            "UserRoles",
            role => role.HasOne(typeof(Role)).WithMany().HasForeignKey("RoleId").OnDelete(DeleteBehavior.Cascade),
            user => user.HasOne(typeof(User)).WithMany().HasForeignKey("UserId").OnDelete(DeleteBehavior.Cascade),
            assignment => assignment.HasKey("UserId", "RoleId"));
        builder.Navigation(user => user.Roles).HasField("_roles");

        // Loaded with every user, so the Domain methods that drop tokens always see them.
        builder.HasMany(user => user.Tokens).WithOne().HasForeignKey(UserTokenConfiguration.UserIdColumn).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(user => user.Tokens).HasField("_tokens").AutoInclude();

        // Removed with the user, and loaded by FindWithRecoveryCodesAsync only: authorize and token requests never need them.
        builder.HasMany(user => user.RecoveryCodes).WithOne().HasForeignKey(UserRecoveryCodeConfiguration.UserIdColumn).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(user => user.RecoveryCodes).HasField("_recoveryCodes");
    }
}
