using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Configurations;

internal sealed class UserTokenConfiguration : IEntityTypeConfiguration<UserToken>
{
    public const string UserIdColumn = "UserId";

    private const int MaxPurposeLength = 32;

    public void Configure(EntityTypeBuilder<UserToken> builder)
    {
        builder.ToTable("UserTokens");

        // One token per user and purpose, so issuing a new one replaces the old.
        builder.HasKey(UserIdColumn, nameof(UserToken.Purpose));
        builder.Property(token => token.Purpose).HasConversion<string>().HasMaxLength(MaxPurposeLength);
        // Every write checks the hash it read, so a re-issue, a use or a prune racing another on the same token loses.
        builder.Property(token => token.TokenHash).IsRequired().HasMaxLength(UserToken.TokenHashLength).IsConcurrencyToken();
        builder.HasIndex(token => token.TokenHash).IsUnique();
        builder.HasIndex(token => token.ExpiresAt);
    }
}
