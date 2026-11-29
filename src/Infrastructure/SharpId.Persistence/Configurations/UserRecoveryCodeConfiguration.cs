using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Configurations;

internal sealed class UserRecoveryCodeConfiguration : IEntityTypeConfiguration<UserRecoveryCode>
{
    public const string UserIdColumn = "UserId";

    public void Configure(EntityTypeBuilder<UserRecoveryCode> builder)
    {
        builder.ToTable("UserRecoveryCodes");

        // The hash is the key, so using a code deletes its row, and a parallel use of the same code affects no row and loses.
        builder.HasKey(code => code.CodeHash);
        builder.Property(code => code.CodeHash).HasMaxLength(UserRecoveryCode.CodeHashLength).ValueGeneratedNever();
        builder.Property<Guid>(UserIdColumn);
        builder.HasIndex(UserIdColumn);
    }
}
