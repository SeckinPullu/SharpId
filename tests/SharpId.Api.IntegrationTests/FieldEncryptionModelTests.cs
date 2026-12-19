using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Persistence.Context;
using SharpId.Persistence.Encryption;

namespace SharpId.Api.IntegrationTests;

/// <summary>Model-level checks that build EF models without opening a database connection.</summary>
public sealed class FieldEncryptionModelTests
{
    [Fact]
    public async Task Hosts_with_different_secrets_get_separate_models()
    {
        await using var first = CreateHost(TestSecrets.MasterSecret);
        await using var second = CreateHost("another-integration-secret-not-for-real-data");

        using var firstScope = first.Services.CreateScope();
        using var secondScope = second.Services.CreateScope();
        var firstContext = firstScope.ServiceProvider.GetRequiredService<SharpIdDbContext>();
        var secondContext = secondScope.ServiceProvider.GetRequiredService<SharpIdDbContext>();

        Assert.NotSame(firstContext.FieldEncryptor, secondContext.FieldEncryptor);
        Assert.NotSame(firstContext.Model, secondContext.Model);
    }

    [Fact]
    public void Marking_a_non_string_property_as_encrypted_fails_model_building()
    {
        var builder = new DbContextOptionsBuilder<NonStringContext>();
        builder.UseNpgsql("Host=unused").UseFieldEncryption();
        using var context = new NonStringContext(builder.Options);

        var exception = Assert.Throws<InvalidOperationException>(() => context.Model);

        Assert.Contains("Only string properties can be encrypted", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Secret_rotation_walks_every_encrypted_entity_type_in_name_order()
    {
        await using var host = CreateHost(TestSecrets.MasterSecret);
        using var scope = host.Services.CreateScope();
        var model = scope.ServiceProvider.GetRequiredService<SharpIdDbContext>().Model;

        Assert.Equal(
            ["DataProtectionKey", "ServerKey", "User"],
            FieldEncryptionExtensions.EncryptedEntityTypes(model).Select(type => type.ClrType.Name));
    }

    [Fact]
    public void An_encrypted_entity_without_a_single_guid_key_cannot_be_rotated()
    {
        var builder = new DbContextOptionsBuilder<IntKeyContext>();
        builder.UseNpgsql("Host=unused").UseFieldEncryption();
        using var context = new IntKeyContext(builder.Options);

        var exception = Assert.Throws<InvalidOperationException>(() => FieldEncryptionExtensions.EncryptedEntityTypes(context.Model));

        Assert.Contains("'IntKeyRecord' has encrypted properties, so it needs a single Guid primary key", exception.Message, StringComparison.Ordinal);
    }

    private static SharpIdFactory CreateHost(string masterSecret)
    {
        var factory = new SharpIdFactory(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "PostgreSql",
            ["Database:ConnectionString"] = ApiProcess.UnreachablePostgreSql,
            ["Database:AutoMigrate"] = "false",
            ["Logging:Database:Enabled"] = "false",
            ["Encryption:MasterSecret"] = masterSecret,
        });
        factory.CreateClient().Dispose();

        return factory;
    }

    private sealed class NonStringRecord
    {
        public Guid Id { get; set; }

        public int Age { get; set; }
    }

    private sealed class IntKeyRecord
    {
        public int Id { get; set; }

        public string? Email { get; set; }
    }

    private sealed class IntKeyContext(DbContextOptions<IntKeyContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<IntKeyRecord>().Property(record => record.Email).IsEncrypted("Record.Email");
            modelBuilder.ApplyFieldEncryption(EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret));
        }
    }

    private sealed class NonStringContext(DbContextOptions<NonStringContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<NonStringRecord>().Property(record => record.Age).IsEncrypted("Record.Age");
            modelBuilder.ApplyFieldEncryption(EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret));
        }
    }
}
