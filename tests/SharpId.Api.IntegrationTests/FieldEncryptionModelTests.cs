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

    private sealed class NonStringContext(DbContextOptions<NonStringContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<NonStringRecord>().Property(record => record.Age).IsEncrypted("Record.Age");
            modelBuilder.ApplyFieldEncryption(EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret));
        }
    }
}
