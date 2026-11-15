using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Configurations;

internal sealed class JobLeaseConfiguration : IEntityTypeConfiguration<JobLease>
{
    public void Configure(EntityTypeBuilder<JobLease> builder)
    {
        builder.ToTable("JobLeases");
        builder.HasKey(lease => lease.Name);
        builder.Property(lease => lease.Name).HasMaxLength(JobLease.MaxNameLength).ValueGeneratedNever();
        builder.Property(lease => lease.Holder).HasMaxLength(JobLease.MaxHolderLength);

        // A Guid rather than LockedUntil, since PostgreSQL rounds timestamps to microseconds and the values would drift apart.
        builder.Property(lease => lease.Version).IsConcurrencyToken();
    }
}
