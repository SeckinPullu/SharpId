using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Options;
using SharpId.Infrastructure.Security;
using SharpId.Persistence.Encryption;

namespace SharpId.Api.IntegrationTests.Infrastructure;

public sealed class PersonRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string? Email { get; set; }

    public string? Nickname { get; set; }
}

/// <summary>A test-only model that uses SharpId's real field encryption extensions.</summary>
internal sealed class EncryptionTestDbContext(DbContextOptions<EncryptionTestDbContext> options, IFieldEncryptor encryptor)
    : DbContext(options), IFieldEncryptingDbContext
{
    public const string EmailContext = "Person.Email";

    public IFieldEncryptor FieldEncryptor => encryptor;

    public DbSet<PersonRecord> People => Set<PersonRecord>();

    public static IFieldEncryptor CreateEncryptor(string masterSecret) =>
        new ServiceCollection()
            .Configure<EncryptionOptions>(options => options.MasterSecret = masterSecret)
            .AddFieldEncryption()
            .BuildServiceProvider()
            .GetRequiredService<IFieldEncryptor>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PersonRecord>(person =>
        {
            person.ToTable("People");
            person.Property(record => record.Email).IsEncrypted(EmailContext);
        });

        modelBuilder.ApplyFieldEncryption(encryptor);
    }
}
