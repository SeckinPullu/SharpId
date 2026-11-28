using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.BackgroundJobs;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

public abstract class TokenLifecycleTests(DatabaseFixture database)
{
    private const string ClientId = "web";
    private const string WorkerId = "worker";
    private const string WorkerSecret = "worker-secret-for-tests";
    private const string Email = "ada.lovelace@example.com";
    private const string ApiScope = "orders.read";
    private static readonly string[] StartupJobs = ["token-pruning", "key-rotation", "log-retention"];
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    // Jobs run right after startup and then stay idle for their interval, so a test can run one by hand without a race.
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
    public async Task Refresh_tokens_rotate_and_a_reused_one_revokes_the_whole_chain()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Explicit, extraPermissions: Permissions.GrantTypes.RefreshToken);
        var first = (await RunFlowAsync(browser, "openid offline_access", approveConsent: true)).GetProperty("refresh_token").GetString()!;

        using var rotated = await PostRefreshAsync(browser, ClientId, first);
        var tokens = await ReadJsonAsync(rotated);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = tokens.GetProperty("refresh_token").GetString()!;
        Assert.NotEqual(first, second);
        await ValidateAsync(tokens.GetProperty("access_token").GetString()!, await JwksAsync(browser), audience: null);
        Assert.InRange(tokens.GetProperty("expires_in").GetInt32(), 890, 900);

        using var reused = await PostRefreshAsync(browser, ClientId, first);
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        Assert.Equal(Errors.InvalidGrant, (await ReadJsonAsync(reused)).GetProperty("error").GetString());

        using var revoked = await PostRefreshAsync(browser, ClientId, second);
        Assert.Equal(HttpStatusCode.BadRequest, revoked.StatusCode);
        Assert.Equal(Errors.InvalidGrant, (await ReadJsonAsync(revoked)).GetProperty("error").GetString());

        // The consent survives, so the legitimate client starts over without the consent page.
        Assert.True((await RunFlowAsync(browser, "openid offline_access", approveConsent: false)).TryGetProperty("refresh_token", out _));
    }

    [Fact]
    public async Task A_refresh_returns_the_names_the_user_has_now()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit, extraPermissions: Permissions.GrantTypes.RefreshToken);
        var original = await RunFlowAsync(browser, "openid profile offline_access");
        var refreshToken = original.GetProperty("refresh_token").GetString()!;
        await SetNamesAsync(connectionString, "Ada", "Byron");

        using var response = await PostRefreshAsync(browser, ClientId, refreshToken);
        var tokens = await ReadJsonAsync(response);

        var idToken = await ValidateAsync(tokens.GetProperty("id_token").GetString()!, await JwksAsync(browser), ClientId);
        Assert.Equal("Ada Byron", idToken.GetClaim("name").Value);
        Assert.Equal(IdToken(original).GetClaim("auth_time").Value, idToken.GetClaim("auth_time").Value);
        Assert.False(idToken.TryGetClaim("email", out _));
        var accessToken = new JsonWebToken(tokens.GetProperty("access_token").GetString()!);
        Assert.DoesNotContain("byron", Base64UrlEncoder.Decode(accessToken.EncodedPayload), StringComparison.OrdinalIgnoreCase);
        Assert.False(accessToken.TryGetClaim("auth_time", out _));
    }

    [Fact]
    public async Task A_refresh_for_a_deactivated_user_fails_with_invalid_grant()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit, extraPermissions: Permissions.GrantTypes.RefreshToken);
        var refreshToken = (await RunFlowAsync(browser, "openid offline_access")).GetProperty("refresh_token").GetString()!;
        await DeactivateAsync(factory);

        using var response = await PostRefreshAsync(browser, ClientId, refreshToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(Errors.InvalidGrant, (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Offline_access_needs_the_refresh_token_permission()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);

        using var response = await browser.GetAsync(AuthorizePath(ClientId, "openid offline_access", NewPkce()), Cancellation);

        // OpenIddict checks client permissions before the redirect URI, so the error goes to the browser rather than the client.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(Errors.InvalidRequest, await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Offline_access_is_asked_on_the_consent_page()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, extraPermissions: Permissions.GrantTypes.RefreshToken);

        using var response = await browser.GetAsync(AuthorizePath(ClientId, "openid offline_access", NewPkce()), Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Stay connected while you are away", await response.Content.ReadAsStringAsync(Cancellation), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Client_credentials_issue_an_access_token_for_the_client_itself()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var client = factory.CreateBrowser();
        await CreateWorkerAsync(factory, Permissions.Prefixes.Scope + ApiScope);

        using var response = await PostTokenAsync(client, WorkerId, WorkerSecret, ("grant_type", "client_credentials"), ("scope", ApiScope));
        var tokens = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var accessToken = await ValidateAsync(tokens.GetProperty("access_token").GetString()!, await JwksAsync(client), audience: null);
        Assert.Equal(WorkerId, accessToken.Subject);
        Assert.Equal(WorkerId, accessToken.GetClaim("client_id").Value);
        Assert.Equal(ApiScope, accessToken.GetClaim("scope").Value);
        Assert.False(tokens.TryGetProperty("refresh_token", out _));
        Assert.False(tokens.TryGetProperty("id_token", out _));
    }

    [Theory]
    [InlineData(Scopes.Email, true)]
    [InlineData(Scopes.Email, false)]
    [InlineData(Scopes.Profile, false)]
    [InlineData(Scopes.OpenId, false)]
    [InlineData(Scopes.OfflineAccess, false)]
    public async Task Client_credentials_cannot_request_user_scopes(string scope, bool permitted)
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var client = factory.CreateBrowser();
        await CreateWorkerAsync(factory, permitted ? [Permissions.Prefixes.Scope + scope] : [Permissions.Prefixes.Scope + ApiScope]);

        using var response = await PostTokenAsync(client, WorkerId, WorkerSecret, ("grant_type", "client_credentials"), ("scope", scope));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(Errors.InvalidScope, (await ReadJsonAsync(response)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Client_credentials_need_the_client_secret()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        using var client = factory.CreateBrowser();
        await CreateWorkerAsync(factory, Permissions.Prefixes.Scope + ApiScope);

        using var response = await PostTokenAsync(client, WorkerId, "wrong-secret", ("grant_type", "client_credentials"), ("scope", ApiScope));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Hosts_on_one_database_never_run_the_same_job_at_once()
    {
        var connectionString = await database.CreateDatabaseAsync();
        var probe = new ConcurrencyProbe();
        var timings = FastTimings with { PollInterval = TimeSpan.FromMilliseconds(20) };

        void Configure(IServiceCollection services) =>
            services.AddSingleton(timings).AddSingleton(probe).AddBackgroundJob<ConcurrencyProbeJob>();

        await using var first = Start(connectionString, Configure);
        await using var second = Start(connectionString, Configure);

        var deadline = DateTimeOffset.UtcNow + WaitTimeout;

        while (probe.Hosts.Count < 2 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(100, Cancellation);
        }

        Assert.Equal(1, probe.MaxConcurrent);
        Assert.Equal(2, probe.Hosts.Count);
        Assert.True(probe.Runs >= 2);
    }

    [Fact]
    public async Task Token_pruning_removes_tokens_that_expired_more_than_a_day_ago()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        var now = DateTimeOffset.UtcNow;
        var old = await CreateTokenAsync(factory, now.AddDays(-3), now.AddDays(-2));
        var recentlyExpired = await CreateTokenAsync(factory, now.AddHours(-2), now.AddHours(-1));
        var valid = await CreateTokenAsync(factory, now.AddDays(-3), now.AddDays(1));

        await RunJobAsync(factory, "token-pruning");

        var remaining = await TokenIdsAsync(factory);
        Assert.DoesNotContain(old, remaining);
        Assert.Contains(recentlyExpired, remaining);
        Assert.Contains(valid, remaining);
    }

    [Fact]
    public async Task Token_pruning_removes_user_tokens_that_expired_more_than_a_day_ago()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        var now = DateTimeOffset.UtcNow;
        var old = await SaveUserWithTokenAsync(factory, "old@example.com", now.AddDays(-3), TimeSpan.FromDays(1));
        var recentlyExpired = await SaveUserWithTokenAsync(factory, "recent@example.com", now.AddHours(-3), TimeSpan.FromHours(1));
        var valid = await SaveUserWithTokenAsync(factory, "valid@example.com", now.AddHours(-1), TimeSpan.FromHours(24));

        await RunJobAsync(factory, "token-pruning");

        var remaining = $"SELECT COUNT(*) FROM {database.Quote("UserTokens")} WHERE {database.Quote("UserId")} = ";
        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, remaining + Literal(old)));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, remaining + Literal(recentlyExpired)));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, remaining + Literal(valid)));
        Assert.Equal(3, await database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote("Users")}"));
    }

    [Fact]
    public async Task Token_pruning_removes_expired_user_tokens_in_batches()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        var now = DateTimeOffset.UtcNow;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();

            // Two tokens per user, the most a user can hold, make 1,500 expired tokens.
            for (var index = 0; index < 750; index++)
            {
                var user = User.Register($"user{index}@example.com", "not-a-real-hash");
                user.IssueToken(UserTokenPurpose.EmailConfirmation, RandomHash(), now.AddDays(-3), TimeSpan.FromHours(1));
                user.IssueToken(UserTokenPurpose.PasswordReset, RandomHash(), now.AddDays(-3), TimeSpan.FromHours(1));
                await users.AddAsync(user, Cancellation);
            }

            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        var recent = await SaveUserWithTokenAsync(factory, "recent@example.com", now.AddHours(-3), TimeSpan.FromHours(1));

        await RunJobAsync(factory, "token-pruning");

        var tokens = $"SELECT COUNT(*) FROM {database.Quote("UserTokens")}";
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, tokens));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, $"{tokens} WHERE {database.Quote("UserId")} = {Literal(recent)}"));
    }

    [Fact]
    public async Task Log_retention_removes_entries_older_than_the_retention_in_batches()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        var now = DateTimeOffset.UtcNow;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var logs = scope.ServiceProvider.GetRequiredService<ILogEntryRepository>();

            for (var index = 0; index < 1_500; index++)
            {
                await logs.AddAsync(new LogEntry(now.AddDays(-31), "Information", "old entry"), Cancellation);
            }

            await logs.AddAsync(new LogEntry(now.AddDays(-29), "Information", "recent entry"), Cancellation);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        await RunJobAsync(factory, "log-retention");

        var messages = $"SELECT COUNT(*) FROM {database.Quote("Logs")} WHERE {database.Quote("Message")} = ";
        Assert.Equal(0, await database.ScalarAsync<int>(connectionString, messages + "'old entry'"));
        Assert.Equal(1, await database.ScalarAsync<int>(connectionString, messages + "'recent entry'"));
    }

    [Fact]
    public async Task Rotation_publishes_a_signing_key_before_it_signs_and_deletes_it_after_retirement()
    {
        var (factory, connectionString) = await StartAsync();
        await using var host = factory;
        using var browser = factory.CreateBrowser();
        (await RegisterAsync(browser, Email)).Dispose();
        await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit, extraPermissions: Permissions.GrantTypes.RefreshToken);
        var originalTokens = await RunFlowAsync(browser, "openid offline_access");
        var original = IdToken(originalTokens);

        // Both keys near the end of their period: the signing successor appears in JWKS while the first key still signs,
        // and the encryption successor encrypts at once.
        await SetKeyAgeAsync(connectionString, "Signing", generation: 1, days: 89);
        await SetKeyAgeAsync(connectionString, "Encryption", generation: 1, days: 90);
        await RunJobAsync(factory, "key-rotation");
        Assert.Equal(2, JwksKeyIds(await JwksAsync(browser)).Count);
        Assert.Equal(original.Kid, IdToken(await RunFlowAsync(browser, "openid")).Kid);

        // Two days later the successor signs, tokens of the first key still validate,
        // and a refresh token signed and encrypted with the retired keys is still accepted.
        await SetKeyAgeAsync(connectionString, "Signing", generation: 1, days: 91);
        await SetKeyAgeAsync(connectionString, "Signing", generation: 2, days: 3);
        await RunJobAsync(factory, "key-rotation");
        var jwks = await JwksAsync(browser);
        var rotated = IdToken(await RunFlowAsync(browser, "openid"));
        Assert.NotEqual(original.Kid, rotated.Kid);
        Assert.Contains(rotated.Kid, JwksKeyIds(jwks));
        await ValidateAsync(original.EncodedToken, jwks, ClientId);
        using var refreshed = await PostRefreshAsync(browser, ClientId, originalTokens.GetProperty("refresh_token").GetString()!);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Equal(rotated.Kid, IdToken(await ReadJsonAsync(refreshed)).Kid);

        // Once the successor signed longer than the retention, the first key goes.
        await SetKeyAgeAsync(connectionString, "Signing", generation: 1, days: 120);
        await SetKeyAgeAsync(connectionString, "Signing", generation: 2, days: 20);
        await RunJobAsync(factory, "key-rotation");
        Assert.Equal([rotated.Kid], JwksKeyIds(await JwksAsync(browser)));
        Assert.Equal(1, await database.ScalarAsync<int>(
            connectionString, $"SELECT COUNT(*) FROM {database.Quote("ServerKeys")} WHERE {database.Quote("Purpose")} = 'Signing'"));
    }

    [Fact]
    public async Task Saving_a_lease_another_replica_changed_meanwhile_raises_a_concurrency_conflict()
    {
        var (factory, _) = await StartAsync();
        await using var host = factory;
        await using var stale = factory.Services.CreateAsyncScope();
        var staleLease = await stale.ServiceProvider.GetRequiredService<IRepository<JobLease>>().FindByIdAsync("token-pruning", Cancellation);

        await using (var other = factory.Services.CreateAsyncScope())
        {
            var lease = await other.ServiceProvider.GetRequiredService<IRepository<JobLease>>().FindByIdAsync("token-pruning", Cancellation);
            Assert.True(lease!.TryAcquire("other-replica", lease.NextRunAt, TimeSpan.FromMinutes(5)));
            await other.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
        }

        Assert.True(staleLease!.TryAcquire("this-replica", staleLease.NextRunAt, TimeSpan.FromMinutes(5)));

        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => stale.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation));
    }

    [Fact]
    public async Task A_mounted_certificate_signs_instead_of_a_database_key()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sharpid-" + Guid.NewGuid().ToString("N"))).FullName;

        try
        {
            var keyId = WriteCertificate(folder);
            var (factory, connectionString) = await StartAsync(
                ("Keys:SigningCertificates:0:CertificatePath", Path.Combine(folder, "tls.crt")),
                ("Keys:SigningCertificates:0:KeyPath", Path.Combine(folder, "tls.key")));
            await using var host = factory;
            using var browser = factory.CreateBrowser();
            (await RegisterAsync(browser, Email)).Dispose();
            await CreateClientAsync(factory.Services, ClientId, ConsentTypes.Implicit);

            var idToken = IdToken(await RunFlowAsync(browser, "openid"));

            Assert.Equal(keyId, idToken.Kid);
            Assert.Equal([keyId], JwksKeyIds(await JwksAsync(browser)));
            Assert.Equal(0, await database.ScalarAsync<int>(
                connectionString, $"SELECT COUNT(*) FROM {database.Quote("ServerKeys")} WHERE {database.Quote("Purpose")} = 'Signing'"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Runs a flow; with <paramref name="approveConsent"/> set, the consent page must appear and is approved.</summary>
    private async Task<JsonElement> RunFlowAsync(HttpClient browser, string scope, bool approveConsent = false)
    {
        var pkce = NewPkce();
        var response = await browser.GetAsync(AuthorizePath(ClientId, scope, pkce), Cancellation);

        if (approveConsent)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await response.Content.ReadAsStringAsync(Cancellation);
            response.Dispose();
            response = await SubmitAsync(browser, page, "/connect/authorize", "submit.accept");
        }

        using var _ = response;
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var code = QueryValue(response.Headers.Location, "code") ?? throw new InvalidOperationException(response.Headers.Location?.ToString());

        return await RedeemAsync(browser, ClientId, code, pkce.Verifier);
    }

    private static JsonWebToken IdToken(JsonElement tokens) => new(tokens.GetProperty("id_token").GetString()!);

    private static List<string> JwksKeyIds(string jwks) => [.. new JsonWebKeySet(jwks).Keys.Select(key => key.Kid)];

    private static async Task CreateWorkerAsync(SharpIdFactory factory, params string[] scopePermissions)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>()
            .CreateAsync(new OpenIddictScopeDescriptor { Name = ApiScope }, Cancellation);

        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = WorkerId,
            ClientSecret = WorkerSecret,
            ClientType = ClientTypes.Confidential,
            Permissions = { Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials },
        };
        descriptor.Permissions.UnionWith(scopePermissions);

        await scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>().CreateAsync(descriptor, Cancellation);
    }

    private static async Task<string> CreateTokenAsync(SharpIdFactory factory, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var token = await tokens.CreateAsync(new OpenIddictTokenDescriptor
        {
            CreationDate = createdAt,
            ExpirationDate = expiresAt,
            Status = Statuses.Valid,
            Subject = Guid.NewGuid().ToString(),
            Type = TokenTypeHints.RefreshToken,
        }, Cancellation);

        return (await tokens.GetIdAsync(token, Cancellation))!;
    }

    private static async Task<Guid> SaveUserWithTokenAsync(SharpIdFactory factory, string email, DateTimeOffset issuedAt, TimeSpan lifetime)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var user = User.Register(email, "not-a-real-hash");
        user.IssueToken(UserTokenPurpose.PasswordReset, RandomHash(), issuedAt, lifetime);
        await scope.ServiceProvider.GetRequiredService<IUserRepository>().AddAsync(user, Cancellation);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);

        return user.Id;
    }

    private static string Literal(Guid id) => $"'{id}'";

    private static string RandomHash() => Convert.ToBase64String(SHA256.HashData(Guid.NewGuid().ToByteArray()));

    private static async Task<List<string>> TokenIdsAsync(SharpIdFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var ids = new List<string>();

        await foreach (var token in tokens.ListAsync(count: null, offset: null, Cancellation))
        {
            ids.Add((await tokens.GetIdAsync(token, Cancellation))!);
        }

        return ids;
    }

    private static Task RunJobAsync(SharpIdFactory factory, string name) =>
        factory.Services.GetServices<IBackgroundJob>().Single(job => job.Name == name).RunAsync(Cancellation);

    private Task SetKeyAgeAsync(string connectionString, string purpose, int generation, int days) =>
        database.ExecuteAsync(
            connectionString,
            $"UPDATE {database.Quote("ServerKeys")} SET {database.Quote("CreatedAt")} = {database.DaysAgoSql(days)} "
            + $"WHERE {database.Quote("Purpose")} = '{purpose}' AND {database.Quote("Generation")} = {generation}");

    private static async Task DeactivateAsync(SharpIdFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().FindByEmailAsync(Email, Cancellation);
        user!.Deactivate();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Cancellation);
    }

    private async Task SetNamesAsync(string connectionString, string firstName, string lastName)
    {
        var encryptor = EncryptionTestDbContext.CreateEncryptor(TestSecrets.MasterSecret);

        await database.ExecuteAsync(
            connectionString,
            $"UPDATE {database.Quote("Users")} SET {database.Quote("FirstName")} = '{encryptor.Encrypt(firstName, "User.FirstName")}', "
            + $"{database.Quote("LastName")} = '{encryptor.Encrypt(lastName, "User.LastName")}'");
    }

    private static string WriteCertificate(string folder)
    {
        using var rsa = RSA.Create(2048);
        using var certificate = new CertificateRequest("CN=SharpId test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        File.WriteAllText(Path.Combine(folder, "tls.crt"), certificate.ExportCertificatePem());
        File.WriteAllText(Path.Combine(folder, "tls.key"), rsa.ExportPkcs8PrivateKeyPem());

        return Base64UrlEncoder.Encode(certificate.GetCertHash(HashAlgorithmName.SHA256));
    }

    private async Task<(SharpIdFactory Factory, string ConnectionString)> StartAsync(params (string Key, string Value)[] settings)
    {
        var connectionString = await database.CreateDatabaseAsync();
        var factory = Start(connectionString, services => services.AddSingleton(FastTimings), settings);
        await WaitForStartupJobsAsync(connectionString);

        return (factory, connectionString);
    }

    private SharpIdFactory Start(string connectionString, Action<IServiceCollection> configureServices, params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = database.Provider.ToString(),
            ["Database:ConnectionString"] = connectionString,
            ["Logging:Database:Enabled"] = "false",
        };

        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var factory = new SharpIdFactory(values, configureServices);
        factory.CreateClient().Dispose();

        return factory;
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

    /// <summary>Shared by two hosts in one test, so it sees runs from both.</summary>
    private sealed class ConcurrencyProbe
    {
        private int _running;
        private int _maxConcurrent;
        private int _runs;

        public ConcurrentDictionary<string, bool> Hosts { get; } = new();

        public int MaxConcurrent => _maxConcurrent;

        public int Runs => _runs;

        public async Task RunAsync(string host, CancellationToken cancellationToken)
        {
            var running = Interlocked.Increment(ref _running);
            InterlockedMax(ref _maxConcurrent, running);

            try
            {
                Hosts[host] = true;
                Interlocked.Increment(ref _runs);
                await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;

            while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current)
            {
            }
        }
    }

    /// <summary>Due again as soon as it finishes, so both hosts keep competing for its lease.</summary>
    private sealed class ConcurrencyProbeJob(ConcurrencyProbe probe) : IBackgroundJob
    {
        private readonly string _host = Guid.NewGuid().ToString("N");

        public string Name => "concurrency-probe";

        public TimeSpan Interval => TimeSpan.Zero;

        public Task RunAsync(CancellationToken cancellationToken) => probe.RunAsync(_host, cancellationToken);
    }
}

public sealed class PostgreSqlTokenLifecycleTests(PostgreSqlFixture database)
    : TokenLifecycleTests(database);

public sealed class SqlServerTokenLifecycleTests(SqlServerFixture database)
    : TokenLifecycleTests(database);
