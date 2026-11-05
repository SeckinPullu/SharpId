using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SharpId.Domain.Entities;

namespace SharpId.Persistence.Configurations;

internal sealed class LogEntryConfiguration : IEntityTypeConfiguration<LogEntry>
{
    public void Configure(EntityTypeBuilder<LogEntry> builder)
    {
        builder.ToTable("Logs");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Level).HasMaxLength(LogEntry.MaxLevelLength).IsRequired();
        builder.HasIndex(entry => entry.Timestamp);
    }
}
