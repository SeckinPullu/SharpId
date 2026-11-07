using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Security;
using SharpId.Persistence.Encryption;

namespace SharpId.Api.IntegrationTests;

public abstract class FieldEncryptionTests(DatabaseFixture database)
{
    private const string Email = "ada.lovelace@example.com";

    private static readonly IFieldEncryptor Encryptor = EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Encrypted_column_holds_ciphertext_while_plain_columns_hold_values()
    {
        var connectionString = await CreateSchemaAsync();
        var person = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email, Nickname = "ada" });

        var raw = await RawEmailAsync(connectionString, person.Id);

        Assert.NotNull(raw);
        Assert.DoesNotContain("ada", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Email, Encryptor.Decrypt(raw, EncryptionTestDbContext.EmailContext));
        Assert.Equal("ada", await RawColumnAsync(connectionString, "Nickname", person.Id));
    }

    [Fact]
    public async Task Equal_values_are_stored_as_different_ciphertexts()
    {
        var connectionString = await CreateSchemaAsync();
        var first = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email });
        var second = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email });

        Assert.NotEqual(await RawEmailAsync(connectionString, first.Id), await RawEmailAsync(connectionString, second.Id));
    }

    [Fact]
    public async Task Null_values_stay_null()
    {
        var connectionString = await CreateSchemaAsync();
        var person = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = null });

        Assert.Null(await RawEmailAsync(connectionString, person.Id));
        Assert.Null((await LoadAsync(connectionString, Encryptor, person.Id)).Email);
    }

    [Fact]
    public async Task Loading_returns_the_plaintext()
    {
        var connectionString = await CreateSchemaAsync();
        var person = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email });

        Assert.Equal(Email, (await LoadAsync(connectionString, Encryptor, person.Id)).Email);
    }

    [Fact]
    public async Task A_tampered_column_fails_to_load()
    {
        var connectionString = await CreateSchemaAsync();
        var person = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email });
        var raw = (await RawEmailAsync(connectionString, person.Id))!;
        var tampered = raw[..20] + (raw[20] == 'A' ? 'B' : 'A') + raw[21..];

        await database.ExecuteAsync(
            connectionString,
            $"UPDATE {database.Quote("People")} SET {database.Quote("Email")} = '{tampered}' WHERE {database.Quote("Id")} = '{person.Id}'");

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => LoadAsync(connectionString, Encryptor, person.Id));
        Assert.True(HasInner<CryptographicException>(exception), exception.ToString());
    }

    [Fact]
    public async Task Contexts_with_different_secrets_in_one_process_keep_separate_models()
    {
        var connectionString = await CreateSchemaAsync();
        var other = EncryptionTestDbContext.CreateEncryptor("another-integration-secret-not-for-real-data");

        var first = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email });
        var second = await SaveAsync(connectionString, other, new PersonRecord { Email = Email });

        var secondRaw = (await RawEmailAsync(connectionString, second.Id))!;

        Assert.Equal(Email, other.Decrypt(secondRaw, EncryptionTestDbContext.EmailContext));
        Assert.ThrowsAny<CryptographicException>(() => Encryptor.Decrypt(secondRaw, EncryptionTestDbContext.EmailContext));
        Assert.Equal(Email, (await LoadAsync(connectionString, Encryptor, first.Id)).Email);
    }

    [Fact]
    public async Task Queries_that_would_run_on_ciphertext_fail_loudly()
    {
        var connectionString = await CreateSchemaAsync();
        await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email, Nickname = "ada" });
        await using var context = CreateContext(connectionString, Encryptor);
        string[] emails = [Email];

        Func<Task>[] queries =
        [
            () => context.People.Where(person => person.Email == Email).ToListAsync(Cancellation),
            () => context.People.Where(person => person.Email!.Contains("ada")).ToListAsync(Cancellation),
            () => context.People.Where(person => person.Email!.StartsWith("ada")).ToListAsync(Cancellation),
            () => context.People.Where(person => emails.Contains(person.Email)).ToListAsync(Cancellation),
            () => context.People.Where(person => EF.Property<string>(person, "Email") == Email).ToListAsync(Cancellation),
            () => context.People.Where(person => string.IsNullOrEmpty(person.Email)).ToListAsync(Cancellation),
            () => context.People.OrderBy(person => person.Email).ToListAsync(Cancellation),
            () => context.People.Select(person => person.Email ?? "none").ToListAsync(Cancellation),
            () => context.People.Select(person => person.Email!.ToLower()).ToListAsync(Cancellation),
        ];

        foreach (var query in queries)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(query);
            Assert.Contains("PersonRecord.Email' is encrypted", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Queries_that_do_not_inspect_ciphertext_still_work()
    {
        var connectionString = await CreateSchemaAsync();
        var person = await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = Email, Nickname = "ada" });
        await SaveAsync(connectionString, Encryptor, new PersonRecord { Email = null, Nickname = "anonymous" });
        await using var context = CreateContext(connectionString, Encryptor);

        Assert.Equal(Email, await context.People.Where(p => p.Id == person.Id).Select(p => p.Email).SingleAsync(Cancellation));
        Assert.Equal(Email, (await context.People.SingleAsync(p => p.Nickname == "ada", Cancellation)).Email);
        Assert.Equal(1, await context.People.CountAsync(p => p.Email == null, Cancellation));
        Assert.Equal(1, await context.People.CountAsync(p => p.Email != null, Cancellation));
    }

    private async Task<string> CreateSchemaAsync()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var context = CreateContext(connectionString, Encryptor);
        await context.Database.EnsureCreatedAsync(Cancellation);

        return connectionString;
    }

    private EncryptionTestDbContext CreateContext(string connectionString, IFieldEncryptor encryptor)
    {
        var builder = new DbContextOptionsBuilder<EncryptionTestDbContext>();
        database.UseProvider(builder, connectionString).UseFieldEncryption();

        return new EncryptionTestDbContext(builder.Options, encryptor);
    }

    private async Task<PersonRecord> SaveAsync(string connectionString, IFieldEncryptor encryptor, PersonRecord person)
    {
        await using var context = CreateContext(connectionString, encryptor);
        context.People.Add(person);
        await context.SaveChangesAsync(Cancellation);

        return person;
    }

    private async Task<PersonRecord> LoadAsync(string connectionString, IFieldEncryptor encryptor, Guid id)
    {
        await using var context = CreateContext(connectionString, encryptor);

        return await context.People.SingleAsync(person => person.Id == id, Cancellation);
    }

    private Task<string?> RawEmailAsync(string connectionString, Guid id) => RawColumnAsync(connectionString, "Email", id);

    private Task<string?> RawColumnAsync(string connectionString, string column, Guid id) =>
        database.ScalarAsync<string>(
            connectionString,
            $"SELECT {database.Quote(column)} FROM {database.Quote("People")} WHERE {database.Quote("Id")} = '{id}'");

    private static bool HasInner<TException>(Exception exception)
        where TException : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException)
            {
                return true;
            }
        }

        return false;
    }
}

public sealed class PostgreSqlFieldEncryptionTests(PostgreSqlFixture database)
    : FieldEncryptionTests(database), IClassFixture<PostgreSqlFixture>;

public sealed class SqlServerFieldEncryptionTests(SqlServerFixture database)
    : FieldEncryptionTests(database), IClassFixture<SqlServerFixture>;
