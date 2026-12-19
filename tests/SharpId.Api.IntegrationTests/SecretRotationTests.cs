using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Abstractions.Security;
using SharpId.Application.Options;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.BackgroundJobs;
using SharpId.Infrastructure.Security;
using SharpId.Persistence.Context;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

/// <summary>Moving stored data from one master secret to another, and the startup checks that guard it.</summary>
public abstract class SecretRotationTests(DatabaseFixture database)
{
    private const string OldSecret = TestSecrets.MasterSecret;
    private const string NewSecret = "rotation-test-new-master-secret-not-for-real-data";
    private const string UnrelatedSecret = "rotation-test-unrelated-secret-not-for-real-data";
    private const string Email = "ada.lovelace@example.com";
    private const string SecondEmail = "grace.hopper@example.com";
    private const string JobName = "secret-rotation";
    private const int BatchSize = 500;

    private static readonly string[] StartupJobs = ["token-pruning", "key-rotation", JobName, "log-retention"];
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    // Jobs run right after the first start and are then not due for their interval, so a test runs the rotation by hand.
    private static readonly BackgroundJobTimings FastTimings = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(100),
        PollJitter = TimeSpan.Zero,
        LockDuration = TimeSpan.FromSeconds(5),
        RenewInterval = TimeSpan.FromMilliseconds(200),
        RetryDelay = TimeSpan.FromHours(1),
    };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rotation_reencrypts_personal_data_indexes_and_keys_so_the_new_secret_alone_reads_them()
    {
        var connectionString = await database.CreateDatabaseAsync();
        string jwks;

        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
            await UpdateUserAsync(first, user =>
            {
                user.UpdateProfile("Ada", "Lovelace", "+441234567890");
                user.EnableMfa("JBSWY3DPEHPK3PXP", [Convert.ToBase64String(SHA256.HashData("recovery-code"u8))], acceptedStep: 1);
            });
            jwks = await JwksAsync(browser);
        }

        // Without rows the checks of every stored key id below would pass on nothing.
        Assert.NotEmpty(await RawValuesAsync(connectionString, "DataProtectionKeys", "Xml"));
        Assert.NotEmpty(await RawValuesAsync(connectionString, "ServerKeys", "Material"));
        Assert.Equal([KeyIdOf(OldSecret)], await StoredKeyIdsAsync(connectionString));

        // A deployment upgraded and rotated at once has no rotation record yet.
        await database.ExecuteAsync(connectionString, $"DELETE FROM {database.Quote("SecretRotations")}");

        await using (var rotating = Start(connectionString, NewSecret, OldSecret))
        {
            await RunJobAsync(rotating);
        }

        Assert.Equal([KeyIdOf(NewSecret)], await StoredKeyIdsAsync(connectionString));
        Assert.Equal(KeyIdOf(NewSecret), await TargetKeyIdAsync(connectionString));
        Assert.Equal(
            Indexer(NewSecret).Compute(Email, "User.Email"),
            await database.ScalarAsync<string>(connectionString, $"SELECT {database.Quote("EmailIndex")} FROM {database.Quote("Users")}"));

        await using var rotated = Start(connectionString, NewSecret);
        using var client = rotated.CreateBrowser();
        Assert.Equal(KeyIds(jwks), KeyIds(await JwksAsync(client)));
        using (var login = await LoginWithAsync(client, Email, Password))
        {
            // The password matched a user found by the new index, and the decrypted TOTP secret asks for the second step.
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.StartsWith("/account/login/mfa", login.Headers.Location?.OriginalString, StringComparison.Ordinal);
        }

        var user = await FindUserAsync(rotated, Email);
        Assert.Equal(("Ada", "Lovelace", "+441234567890", "JBSWY3DPEHPK3PXP"), (user.FirstName, user.LastName, user.PhoneNumber, user.TotpSecret));
        Assert.All(
            await RawValuesAsync(connectionString, "DataProtectionKeys", "Xml"),
            xml => Assert.StartsWith("<key ", Encryptor(NewSecret).Decrypt(xml, "DataProtectionKey.Xml"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_completed_rotation_leaves_the_data_alone_on_later_runs()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            (await RegisterAsync(first.CreateBrowser(), Email)).Dispose();
        }

        await using var rotating = Start(connectionString, NewSecret, OldSecret);
        await RunJobAsync(rotating);
        var before = await RawValuesAsync(connectionString, "Users", "Email");

        await RunJobAsync(rotating);

        Assert.Equal(before, await RawValuesAsync(connectionString, "Users", "Email"));
    }

    [Fact]
    public async Task Rotation_renews_user_versions_but_keeps_update_times()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
        }

        var users = await RowsByIdAsync(connectionString, "Users", "UpdatedAt", "Version");
        var serverKeys = await RowsByIdAsync(connectionString, "ServerKeys", "UpdatedAt");
        Assert.NotEmpty(users);
        Assert.NotEmpty(serverKeys);

        await using (var rotating = Start(connectionString, NewSecret, OldSecret))
        {
            await RunJobAsync(rotating);
        }

        Assert.Equal([KeyIdOf(NewSecret)], await StoredKeyIdsAsync(connectionString));
        var rotatedUsers = await RowsByIdAsync(connectionString, "Users", "UpdatedAt", "Version");
        Assert.All(users, user => Assert.Equal(user.Value[0], rotatedUsers[user.Key][0]));
        Assert.All(users, user => Assert.NotEqual(user.Value[1], rotatedUsers[user.Key][1]));
        var rotatedServerKeys = await RowsByIdAsync(connectionString, "ServerKeys", "UpdatedAt");
        Assert.All(serverKeys, key => Assert.Equal(key.Value[0], rotatedServerKeys[key.Key][0]));
    }

    [Fact]
    public async Task Swapping_back_before_the_job_ran_with_the_new_secret_still_reencrypts_its_records()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
        }

        // The rotation is still completed for the old key, but a replica with the new secret already wrote a user with it.
        await using (var rotating = Start(connectionString, NewSecret, OldSecret))
        {
            using var browser = rotating.CreateBrowser();
            (await RegisterAsync(browser, SecondEmail)).Dispose();
        }

        Assert.Contains(KeyIdOf(NewSecret), await StoredKeyIdsAsync(connectionString));

        await using (var aborting = Start(connectionString, OldSecret, NewSecret))
        {
            await RunJobAsync(aborting);
        }

        Assert.Equal([KeyIdOf(OldSecret)], await StoredKeyIdsAsync(connectionString));
        Assert.Equal(KeyIdOf(OldSecret), await CompletedTargetAsync(connectionString));

        await using var restored = Start(connectionString, OldSecret);
        using var login = await LoginWithAsync(restored.CreateBrowser(), SecondEmail, Password);
        Assert.True(SetsSession(login));
    }

    [Fact]
    public async Task Removing_the_old_secret_after_a_finished_rotation_starts_no_new_scan()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
        }

        await using (var rotating = Start(connectionString, NewSecret, OldSecret))
        {
            await RunJobAsync(rotating);
        }

        Assert.Equal($"{KeyIdOf(NewSecret)},{KeyIdOf(OldSecret)}", await database.ScalarAsync<string>(
            connectionString, $"SELECT {database.Quote("CoveredKeyIds")} FROM {database.Quote("SecretRotations")}"));
        var emails = await RawValuesAsync(connectionString, "Users", "Email");
        var version = await database.ScalarAsync<Guid>(
            connectionString, $"SELECT {database.Quote("Version")} FROM {database.Quote("SecretRotations")}");

        await using (var rotated = Start(connectionString, NewSecret))
        {
            await RunJobAsync(rotated);
        }

        Assert.Equal(emails, await RawValuesAsync(connectionString, "Users", "Email"));
        Assert.Equal(version, await database.ScalarAsync<Guid>(
            connectionString, $"SELECT {database.Quote("Version")} FROM {database.Quote("SecretRotations")}"));
    }

    [Fact]
    public async Task Before_the_job_runs_sign_in_and_the_duplicate_check_find_users_by_their_old_index()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            (await RegisterAsync(first.CreateBrowser(), Email)).Dispose();
        }

        var oldIndex = Indexer(OldSecret).Compute(Email, "User.Email");
        await using var rotating = Start(connectionString, NewSecret, OldSecret);

        using (var duplicate = await RegisterAsync(rotating.CreateBrowser(), "Ada.Lovelace@Example.com"))
        {
            Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
            Assert.Contains("This email is already registered.", await duplicate.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
        }

        Assert.Equal(oldIndex, await database.ScalarAsync<string>(
            connectionString, $"SELECT {database.Quote("EmailIndex")} FROM {database.Quote("Users")}"));

        using var login = await LoginWithAsync(rotating.CreateBrowser(), Email, Password);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.True(SetsSession(login));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Users")}"));
    }

    [Fact]
    public async Task An_unreadable_record_stops_the_run_and_the_next_run_resumes_from_the_cursor()
    {
        var connectionString = await database.CreateDatabaseAsync();
        List<Guid> ids;

        await using (var first = await StartFirstAsync(connectionString))
        {
            ids = await SeedUsersAsync(first, BatchSize + 20);
        }

        var unreadable = ids[BatchSize + 10];
        await SetFirstNameAsync(connectionString, unreadable, Encryptor(UnrelatedSecret).Encrypt("Mallory", "User.FirstName"));

        await using var rotating = Start(connectionString, NewSecret, OldSecret);

        var exception = await Assert.ThrowsAsync<UnreadableRecordException>(() => RunJobAsync(rotating));
        Assert.Equal("User", exception.EntityType);
        Assert.Equal(unreadable, exception.Id);
        Assert.Equal("User", await database.ScalarAsync<string>(
            connectionString, $"SELECT {database.Quote("EntityType")} FROM {database.Quote("SecretRotations")}"));
        Assert.Equal(ids[BatchSize - 1], await database.ScalarAsync<Guid>(
            connectionString, $"SELECT {database.Quote("LastId")} FROM {database.Quote("SecretRotations")}"));

        var firstBatch = await FirstNamesAsync(connectionString);
        Assert.All(ids.Take(BatchSize), id => Assert.Equal(KeyIdOf(NewSecret), KeyIdOfCiphertext(firstBatch[id])));
        Assert.All(ids.Skip(BatchSize).Where(id => id != unreadable), id => Assert.Equal(KeyIdOf(OldSecret), KeyIdOfCiphertext(firstBatch[id])));

        // The run fails at the same record until it is readable again.
        await Assert.ThrowsAsync<UnreadableRecordException>(() => RunJobAsync(rotating));
        await SetFirstNameAsync(connectionString, unreadable, Encryptor(OldSecret).Encrypt("Restored", "User.FirstName"));

        await RunJobAsync(rotating);

        var finished = await FirstNamesAsync(connectionString);
        Assert.All(ids.Take(BatchSize), id => Assert.Equal(firstBatch[id], finished[id]));
        Assert.All(ids, id => Assert.Equal(KeyIdOf(NewSecret), KeyIdOfCiphertext(finished[id])));
        Assert.NotNull(await database.ScalarAsync<string>(
            connectionString, $"SELECT {database.Quote("TargetKeyId")} FROM {database.Quote("SecretRotations")} WHERE {database.Quote("CompletedAt")} IS NOT NULL"));
    }

    [Fact]
    public async Task Swapping_the_secrets_back_aborts_a_rotation_and_reencrypts_everything_with_the_old_secret()
    {
        var (connectionString, jwks) = await PartlyRotateAsync();
        await SetFirstNameAsync(connectionString, null, Encryptor(OldSecret).Encrypt("Restored", "User.FirstName"));
        Assert.Contains(KeyIdOf(NewSecret), await StoredKeyIdsAsync(connectionString));

        await using (var aborting = Start(connectionString, OldSecret, NewSecret))
        {
            await RunJobAsync(aborting);
        }

        Assert.Equal([KeyIdOf(OldSecret)], await StoredKeyIdsAsync(connectionString));
        Assert.Equal(KeyIdOf(OldSecret), await TargetKeyIdAsync(connectionString));

        await using var restored = Start(connectionString, OldSecret);
        using var client = restored.CreateBrowser();
        Assert.Equal(KeyIds(jwks), KeyIds(await JwksAsync(client)));
        using var login = await LoginWithAsync(client, Email, Password);
        Assert.True(SetsSession(login));
    }

    [Fact]
    public async Task A_user_changed_during_a_batch_is_read_again_and_still_reencrypted()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
        }

        var interference = new SaveInterference();
        await using var rotating = Start(connectionString, NewSecret, [OldSecret], services => SaveInterference.Install(services, interference));

        // A sign-in-like write that leaves the encrypted values alone but renews the user's version.
        interference.Next = async provider =>
        {
            var user = await provider.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation);
            user!.ConfirmEmail();
            await provider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        };

        await RunJobAsync(rotating);

        Assert.Null(interference.Next);
        Assert.Equal(1, interference.Conflicts);
        Assert.Equal([KeyIdOf(NewSecret)], await StoredKeyIdsAsync(connectionString));
        Assert.True((await FindUserAsync(rotating, Email)).EmailConfirmed);
        Assert.NotNull(await CompletedTargetAsync(connectionString));
    }

    [Fact]
    public async Task A_cursor_on_an_unknown_entity_type_walks_every_type_again()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
        }

        // As a newer release would find it after an entity type stopped holding encrypted values.
        await database.ExecuteAsync(
            connectionString,
            $"UPDATE {database.Quote("SecretRotations")} SET {database.Quote("TargetKeyId")} = '{KeyIdOf(NewSecret)}', "
            + $"{database.Quote("CompletedAt")} = NULL, {database.Quote("EntityType")} = 'RemovedEntity', {database.Quote("LastId")} = NULL");

        await using (var rotating = Start(connectionString, NewSecret, OldSecret))
        {
            await RunJobAsync(rotating);
        }

        Assert.NotEmpty(await RawValuesAsync(connectionString, "Users", "Email"));
        Assert.NotEmpty(await RawValuesAsync(connectionString, "ServerKeys", "Material"));
        Assert.Equal([KeyIdOf(NewSecret)], await StoredKeyIdsAsync(connectionString));
        Assert.Equal(KeyIdOf(NewSecret), await CompletedTargetAsync(connectionString));
    }

    [Theory]
    [InlineData(UnrelatedSecret)]
    [InlineData(NewSecret)]
    public async Task A_master_secret_that_derives_no_stored_key_stops_the_host(string masterSecret)
    {
        var connectionString = await database.CreateDatabaseAsync();
        await (await StartFirstAsync(connectionString)).DisposeAsync();

        // The second case replaces the secret without moving the old one to the previous secrets.
        var failure = await StartFailingAsync(connectionString, masterSecret);

        Assert.Contains($"encrypted with key {KeyIdOf(OldSecret)}, which no configured secret derives", failure, StringComparison.Ordinal);
        Assert.DoesNotContain(masterSecret, failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removing_the_previous_secret_before_the_rotation_finished_stops_the_host()
    {
        var (connectionString, _) = await PartlyRotateAsync();

        var failure = await StartFailingAsync(connectionString, NewSecret);

        Assert.Contains(
            $"with key {KeyIdOf(NewSecret)} has not finished, but Encryption__PreviousSecrets is empty", failure, StringComparison.Ordinal);
    }

    // Leaves a rotation to the new secret that stopped at a user whose value no configured secret reads.
    private async Task<(string ConnectionString, string Jwks)> PartlyRotateAsync()
    {
        var connectionString = await database.CreateDatabaseAsync();
        string jwks;

        await using (var first = await StartFirstAsync(connectionString))
        {
            using var browser = first.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
            jwks = await JwksAsync(browser);
        }

        await SetFirstNameAsync(connectionString, null, Encryptor(UnrelatedSecret).Encrypt("Mallory", "User.FirstName"));

        await using (var rotating = Start(connectionString, NewSecret, OldSecret))
        {
            await Assert.ThrowsAsync<UnreadableRecordException>(() => RunJobAsync(rotating));
        }

        Assert.Equal("User", await database.ScalarAsync<string>(
            connectionString, $"SELECT {database.Quote("EntityType")} FROM {database.Quote("SecretRotations")}"));

        return (connectionString, jwks);
    }

    private async Task<SharpIdFactory> StartFirstAsync(string connectionString)
    {
        var factory = Start(connectionString, OldSecret);
        await WaitForStartupJobsAsync(connectionString);

        return factory;
    }

    private SharpIdFactory Start(string connectionString, string masterSecret, params string[] previousSecrets) =>
        Start(connectionString, masterSecret, previousSecrets, configureServices: null);

    private SharpIdFactory Start(
        string connectionString, string masterSecret, string[] previousSecrets, Action<IServiceCollection>? configureServices)
    {
        var factory = CreateFactory(connectionString, masterSecret, previousSecrets, configureServices);
        factory.CreateClient().Dispose();

        return factory;
    }

    // The real process, since a host that stops must end with a clear error and a failing exit code.
    private async Task<string> StartFailingAsync(string connectionString, string masterSecret)
    {
        using var api = ApiProcess.Start(
            "http://127.0.0.1:0",
            ("Database__Provider", database.Provider.ToString()),
            ("Database__ConnectionString", connectionString),
            ("Server__Issuer", "https://auth.example.com"),
            ("Logging__Database__Enabled", "false"),
            ("Encryption__MasterSecret", masterSecret));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));

        await api.WaitForExitAsync(timeout.Token);

        Assert.Equal(1, api.ExitCode);

        return api.Output + api.Errors;
    }

    private SharpIdFactory CreateFactory(
        string connectionString, string masterSecret, string[] previousSecrets, Action<IServiceCollection>? configureServices)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Database:Provider"] = database.Provider.ToString(),
            ["Database:ConnectionString"] = connectionString,
            ["Logging:Database:Enabled"] = "false",
            ["Encryption:MasterSecret"] = masterSecret,
        };

        for (var index = 0; index < previousSecrets.Length; index++)
        {
            settings[$"Encryption:PreviousSecrets:{index}"] = previousSecrets[index];
        }

        return new SharpIdFactory(settings, services =>
        {
            services.AddSingleton(FastTimings);
            configureServices?.Invoke(services);
        });
    }

    private async Task WaitForStartupJobsAsync(string connectionString)
    {
        var sql = $"SELECT COUNT(*) FROM {database.Quote("JobLeases")} WHERE {database.Quote("Holder")} IS NULL AND {database.Quote("Name")} IN ("
            + string.Join(", ", StartupJobs.Select(name => $"'{name}'")) + ")";
        var deadline = DateTimeOffset.UtcNow + WaitTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await database.ScalarAsync<int>(connectionString, sql) == StartupJobs.Length)
            {
                return;
            }

            await Task.Delay(100, Cancellation);
        }

        Assert.Fail("The background jobs did not finish their first run in time.");
    }

    private static Task RunJobAsync(SharpIdFactory factory) =>
        factory.Services.GetServices<IBackgroundJob>().Single(job => job.Name == JobName).RunAsync(Cancellation);

    private static async Task UpdateUserAsync(SharpIdFactory factory, Action<User> change)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation);
        change(user!);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
    }

    private static async Task<User> FindUserAsync(SharpIdFactory factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();

        return (await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync(email, Cancellation))!;
    }

    // Returns the ids in the database's own key order, which the rotation walks.
    private static async Task<List<Guid>> SeedUsersAsync(SharpIdFactory factory, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();

        for (var index = 0; index < count; index++)
        {
            var user = User.Register($"user{index}@example.com", "not-a-real-hash");
            user.UpdateProfile($"First{index}", $"Last{index}", phoneNumber: null);
            await users.AddAsync(user, Cancellation);
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);

        return await scope.ServiceProvider.GetRequiredService<SharpIdDbContext>().Set<User>()
            .OrderBy(user => user.Id)
            .Select(user => user.Id)
            .ToListAsync(Cancellation);
    }

    private Task SetFirstNameAsync(string connectionString, Guid? id, string ciphertext) =>
        database.ExecuteAsync(
            connectionString,
            $"UPDATE {database.Quote("Users")} SET {database.Quote("FirstName")} = '{ciphertext}'"
            + (id is null ? string.Empty : $" WHERE {database.Quote("Id")} = '{id}'"));

    private async Task<Dictionary<Guid, string>> FirstNamesAsync(string connectionString) =>
        (await database.RowsAsync(
            connectionString, $"SELECT {database.Quote("Id")}, {database.Quote("FirstName")} FROM {database.Quote("Users")}"))
        .ToDictionary(row => (Guid)row[0]!, row => (string)row[1]!);

    private Task<string?> CompletedTargetAsync(string connectionString) =>
        database.ScalarAsync<string>(
            connectionString,
            $"SELECT {database.Quote("TargetKeyId")} FROM {database.Quote("SecretRotations")} WHERE {database.Quote("CompletedAt")} IS NOT NULL");

    private async Task<Dictionary<Guid, object?[]>> RowsByIdAsync(string connectionString, string table, params string[] columns) =>
        (await database.RowsAsync(
            connectionString,
            $"SELECT {database.Quote("Id")}, {string.Join(", ", columns.Select(database.Quote))} FROM {database.Quote(table)}"))
        .ToDictionary(row => (Guid)row[0]!, row => row[1..]);

    private Task<string?> TargetKeyIdAsync(string connectionString) =>
        database.ScalarAsync<string>(connectionString, $"SELECT {database.Quote("TargetKeyId")} FROM {database.Quote("SecretRotations")}");

    // The key ids of every encrypted value stored anywhere, which the rotation moves to the current key.
    private async Task<List<string>> StoredKeyIdsAsync(string connectionString)
    {
        (string Table, string Column)[] columns =
        [
            ("Users", "Email"), ("Users", "FirstName"), ("Users", "LastName"), ("Users", "PhoneNumber"), ("Users", "TotpSecret"),
            ("ServerKeys", "Material"), ("DataProtectionKeys", "Xml"),
        ];
        var keyIds = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var (table, column) in columns)
        {
            foreach (var value in await RawValuesAsync(connectionString, table, column))
            {
                keyIds.Add(KeyIdOfCiphertext(value));
            }
        }

        return [.. keyIds];
    }

    private async Task<List<string>> RawValuesAsync(string connectionString, string table, string column) =>
        [.. (await database.RowsAsync(
            connectionString,
            $"SELECT {database.Quote(column)} FROM {database.Quote(table)} WHERE {database.Quote(column)} IS NOT NULL ORDER BY {database.Quote("Id")}"))
            .Select(row => (string)row[0]!)];

    private static string KeyIdOf(string secret) => KeyIdOfCiphertext(Encryptor(secret).Encrypt("probe", "Test.Probe"));

    private static string KeyIdOfCiphertext(string ciphertext) => Convert.ToHexStringLower(Convert.FromBase64String(ciphertext).AsSpan(1, 4));

    private static List<string> KeyIds(string jwks) => [.. new JsonWebKeySet(jwks).Keys.Select(key => key.Kid).Order(StringComparer.Ordinal)];

    private static IFieldEncryptor Encryptor(string secret) => EncryptionTestDbContext.CreateEncryptor(secret);

    private static IBlindIndexer Indexer(string secret) =>
        new ServiceCollection()
            .Configure<EncryptionOptions>(options => options.MasterSecret = secret)
            .AddFieldEncryption()
            .BuildServiceProvider()
            .GetRequiredService<IBlindIndexer>();
}

/// <summary>Runs a write from another scope right before the next save that updates a user, as a concurrent sign-in would.</summary>
internal sealed class SaveInterference
{
    /// <summary>The write to run once.</summary>
    public Func<IServiceProvider, Task>? Next;

    public int Conflicts;

    public static void Install(IServiceCollection services, SaveInterference interference)
    {
        var real = services.Single(service => service.ServiceType == typeof(IUnitOfWork));
        services.Remove(real);
        services.AddScoped(real.ImplementationType!);
        services.AddScoped<IUnitOfWork>(provider => new InterferingSaves(
            (IUnitOfWork)provider.GetRequiredService(real.ImplementationType!),
            provider.GetRequiredService<SharpIdDbContext>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            interference));
    }

    private sealed class InterferingSaves(
        IUnitOfWork inner, SharpIdDbContext dbContext, IServiceScopeFactory scopes, SaveInterference interference) : IUnitOfWork
    {
        public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (dbContext.ChangeTracker.Entries<User>().Any(entry => entry.State == EntityState.Modified)
                && Interlocked.Exchange(ref interference.Next, null) is { } write)
            {
                await using var scope = scopes.CreateAsyncScope();
                await write(scope.ServiceProvider);
            }

            try
            {
                return await inner.SaveChangesAsync(cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                Interlocked.Increment(ref interference.Conflicts);

                throw;
            }
        }

        public void DiscardChanges() => inner.DiscardChanges();
    }
}

public sealed class PostgreSqlSecretRotationTests(PostgreSqlFixture database) : SecretRotationTests(database);

public sealed class SqlServerSecretRotationTests(SqlServerFixture database) : SecretRotationTests(database);
