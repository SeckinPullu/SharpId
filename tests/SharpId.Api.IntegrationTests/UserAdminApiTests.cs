using System.Net;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SharpId.Api.IntegrationTests.Infrastructure;
using static SharpId.Api.IntegrationTests.Infrastructure.AdminApiClient;
using static SharpId.Api.IntegrationTests.Infrastructure.OidcTestClient;

namespace SharpId.Api.IntegrationTests;

public abstract class UserAdminApiTests(DatabaseFixture database)
{
    private const string Email = "ada.lovelace@example.com";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_is_created_read_listed_updated_and_deleted()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync(), settings: [("Registration:Enabled", "false")]);
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);

        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/users", admin,
            new { email = Email, password = Password, firstName = "Ada", lastName = "Lovelace", phoneNumber = "+905551234567" });
        var user = await ReadJsonAsync(created);
        var id = user.GetProperty("id").GetString();
        var read = await GetJsonAsync(client, admin, $"/api/v1/users/{id}");
        var byEmail = await GetJsonAsync(client, admin, "/api/v1/users?email=ADA.LOVELACE@example.com");
        var updated = await WriteAsync(client, HttpMethod.Put, $"/api/v1/users/{id}", admin, new { email = "augusta@example.com", firstName = "Augusta" });
        using var deleted = await SendAsync(client, HttpMethod.Delete, $"/api/v1/users/{id}", admin);
        using var gone = await SendAsync(client, HttpMethod.Get, $"/api/v1/users/{id}", admin);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"/api/v1/users/{id}", created.Headers.Location?.AbsolutePath);
        Assert.True(user.GetProperty("isActive").GetBoolean());
        Assert.True(user.GetProperty("hasPassword").GetBoolean());
        Assert.False(user.GetProperty("emailConfirmed").GetBoolean());
        Assert.False(user.TryGetProperty("passwordHash", out _));
        Assert.Equal("+905551234567", read.GetProperty("phoneNumber").GetString());
        Assert.Equal(1, byEmail.GetProperty("total").GetInt32());
        Assert.Equal("augusta@example.com", updated.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("lastName").ValueKind);
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("phoneNumber").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await AssertProblemAsync(gone, HttpStatusCode.NotFound, "user.not_found", field: null);
    }

    [Fact]
    public async Task User_endpoints_answer_problem_details_for_invalid_and_taken_values()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        var first = await WriteAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = Email });
        var second = await WriteAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = "grace@example.com" });

        using var invalid = await SendAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = "x@example.com", phoneNumber = "0555", password = "weak" });
        using var taken = await SendAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = " Ada.Lovelace@Example.com " });
        using var takenByUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/users/{second.GetProperty("id").GetString()}", admin, new { email = Email });
        using var weakPassword = await SendAsync(client, HttpMethod.Post, $"/api/v1/users/{first.GetProperty("id").GetString()}/password", admin, new { password = "short" });
        using var notAGuid = await SendAsync(client, HttpMethod.Get, "/api/v1/users/nobody", admin);

        await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "user.invalid", "phoneNumber");
        await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "user.invalid", "password");
        await AssertProblemAsync(taken, HttpStatusCode.Conflict, "user.email_taken", "email");
        await AssertProblemAsync(takenByUpdate, HttpStatusCode.Conflict, "user.email_taken", "email");
        await AssertProblemAsync(weakPassword, HttpStatusCode.BadRequest, "user.invalid", "password");
        Assert.Equal(HttpStatusCode.NotFound, notAGuid.StatusCode);
    }

    [Fact]
    public async Task A_user_without_a_password_cannot_sign_in_until_an_admin_sets_one()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        var user = await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = Email });

        using var before = await LoginAsync(browser, Email, returnUrl: null);
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{user.GetProperty("id").GetString()}/password", admin, new { password = Password });
        using var after = await LoginAsync(browser, Email, returnUrl: null);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
    }

    [Fact]
    public async Task A_deactivated_user_cannot_sign_in_and_an_activated_one_can()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        var id = (await WriteAsync(browser, HttpMethod.Post, "/api/v1/users", admin, new { email = Email, password = Password })).GetProperty("id").GetString();

        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/deactivate", admin);
        using var inactive = await LoginAsync(browser, Email, returnUrl: null);
        await WriteAsync(browser, HttpMethod.Post, $"/api/v1/users/{id}/activate", admin);
        using var active = await LoginAsync(browser, Email, returnUrl: null);

        Assert.Equal(HttpStatusCode.OK, inactive.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, active.StatusCode);
    }

    [Fact]
    public async Task Access_tokens_carry_the_roles_as_an_array_that_a_refresh_brings_up_to_date()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid", "profile", "offline_access"));
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/roles", admin, new { name = "admin", description = "Administrators" });
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/roles", admin, new { name = "writer" });
        (await RegisterAsync(browser, Email)).Dispose();
        var id = (await GetJsonAsync(browser, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0].GetProperty("id").GetString();
        await WriteAsync(browser, HttpMethod.Put, $"/api/v1/users/{id}/roles/admin", admin);
        await WriteAsync(browser, HttpMethod.Put, $"/api/v1/users/{id}/roles/admin", admin);

        var tokens = await SignInForTokensAsync(browser, "web", "openid profile offline_access");
        await WriteAsync(browser, HttpMethod.Put, $"/api/v1/users/{id}/roles/writer", admin);
        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/roles/admin", admin);
        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/roles/admin", admin);
        using var refreshed = await PostRefreshAsync(browser, "web", tokens.GetProperty("refresh_token").GetString()!);
        var refreshedTokens = await ReadJsonAsync(refreshed);
        var roles = await GetJsonAsync(browser, admin, $"/api/v1/users/{id}/roles");

        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}/roles/writer", admin);
        using var withoutRoles = await PostRefreshAsync(browser, "web", refreshedTokens.GetProperty("refresh_token").GetString()!);
        var lastAccessToken = (await ReadJsonAsync(withoutRoles)).GetProperty("access_token").GetString()!;
        var userInfo = await GetJsonAsync(browser, refreshedTokens.GetProperty("access_token").GetString()!, "/connect/userinfo");

        Assert.Equal(["admin"], RoleClaim(tokens.GetProperty("access_token").GetString()!));
        Assert.Equal(["writer"], RoleClaim(refreshedTokens.GetProperty("access_token").GetString()!));
        Assert.False(new JsonWebToken(lastAccessToken).TryGetPayloadValue<object>("role", out _));
        Assert.False(new JsonWebToken(tokens.GetProperty("id_token").GetString()!).TryGetPayloadValue<object>("role", out _));
        Assert.False(userInfo.TryGetProperty("role", out _));
        Assert.Equal(["writer"], roles.EnumerateArray().Select(role => role.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task A_user_without_roles_and_a_client_acting_for_itself_get_no_role_claim()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid"));
        (await RegisterAsync(browser, Email)).Dispose();

        var userToken = new JsonWebToken(await SignInAsync(browser, "web", "openid"));

        Assert.False(userToken.TryGetPayloadValue<object>("role", out _));
        Assert.False(new JsonWebToken(admin).TryGetPayloadValue<object>("role", out _));
    }

    [Fact]
    public async Task Deleting_a_role_removes_it_from_users_and_the_role_filter_follows()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await WriteAsync(client, HttpMethod.Post, "/api/v1/roles", admin, new { name = "auditor" });
        var ada = (await WriteAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = Email })).GetProperty("id").GetString();
        await WriteAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = "grace@example.com" });
        await WriteAsync(client, HttpMethod.Put, $"/api/v1/users/{ada}/roles/auditor", admin);

        var auditors = await GetJsonAsync(client, admin, "/api/v1/users?role=auditor");
        var auditorsNamedGrace = await GetJsonAsync(client, admin, "/api/v1/users?role=auditor&email=grace@example.com");
        await WriteAsync(client, HttpMethod.Delete, "/api/v1/roles/auditor", admin);
        var afterDelete = await GetJsonAsync(client, admin, "/api/v1/users?role=auditor");
        var adaRoles = await GetJsonAsync(client, admin, $"/api/v1/users/{ada}/roles");

        Assert.Equal([ada], auditors.GetProperty("items").EnumerateArray().Select(user => user.GetProperty("id").GetString()));
        Assert.Equal(0, auditorsNamedGrace.GetProperty("total").GetInt32());
        Assert.Equal(0, afterDelete.GetProperty("total").GetInt32());
        Assert.Equal(0, adaRoles.GetArrayLength());
    }

    [Fact]
    public async Task Role_endpoints_answer_problem_details_and_keep_names_fixed()
    {
        await using var factory = await StartAdminAsync(database, await database.CreateDatabaseAsync());
        using var client = factory.CreateBrowser();
        var admin = await AdminTokenAsync(client);
        await WriteAsync(client, HttpMethod.Post, "/api/v1/roles", admin, new { name = "writer", description = "Writes" });
        await WriteAsync(client, HttpMethod.Post, "/api/v1/roles", admin, new { name = "admin" });
        var user = (await WriteAsync(client, HttpMethod.Post, "/api/v1/users", admin, new { email = Email })).GetProperty("id").GetString();

        using var duplicate = await SendAsync(client, HttpMethod.Post, "/api/v1/roles", admin, new { name = "writer" });
        using var malformed = await SendAsync(client, HttpMethod.Post, "/api/v1/roles", admin, new { name = "Writer" });
        using var renamed = await SendAsync(client, HttpMethod.Put, "/api/v1/roles/writer", admin, new { name = "author" });
        var described = await WriteAsync(client, HttpMethod.Put, "/api/v1/roles/writer", admin, new { description = "Writes articles" });
        var list = await GetJsonAsync(client, admin, "/api/v1/roles");
        using var unknownRole = await SendAsync(client, HttpMethod.Put, $"/api/v1/users/{user}/roles/ghost", admin);
        using var wrongCase = await SendAsync(client, HttpMethod.Get, "/api/v1/roles/Writer", admin);
        using var unknownUser = await SendAsync(client, HttpMethod.Put, $"/api/v1/users/{Guid.NewGuid()}/roles/writer", admin);

        await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "role.exists", "name");
        await AssertProblemAsync(malformed, HttpStatusCode.BadRequest, "role.invalid", "name");
        await AssertProblemAsync(renamed, HttpStatusCode.BadRequest, "role.name_immutable", "name");
        Assert.Equal("Writes articles", described.GetProperty("description").GetString());
        Assert.Equal(["admin", "writer"], list.GetProperty("items").EnumerateArray().Select(role => role.GetProperty("name").GetString()));
        await AssertProblemAsync(unknownRole, HttpStatusCode.NotFound, "role.not_found", field: null);
        await AssertProblemAsync(wrongCase, HttpStatusCode.NotFound, "role.not_found", field: null);
        await AssertProblemAsync(unknownUser, HttpStatusCode.NotFound, "user.not_found", field: null);
    }

    [Fact]
    public async Task Deleting_a_user_deletes_their_consents_and_tokens()
    {
        var connectionString = await database.CreateDatabaseAsync();
        await using var factory = await StartAdminAsync(database, connectionString);
        using var browser = factory.CreateBrowser();
        var admin = await AdminTokenAsync(browser);
        await WriteAsync(browser, HttpMethod.Post, "/api/v1/clients", admin, WebClient("web", "openid", "offline_access"));
        (await RegisterAsync(browser, Email)).Dispose();
        await SignInForTokensAsync(browser, "web", "openid offline_access");
        var id = (await GetJsonAsync(browser, admin, $"/api/v1/users?email={Email}")).GetProperty("items")[0].GetProperty("id").GetString()!;
        var subject = $"{database.Quote("Subject")} = '{id}'";
        Assert.True(await CountAsync(connectionString, "OpenIddictTokens", subject) > 0);
        Assert.True(await CountAsync(connectionString, "OpenIddictAuthorizations", subject) > 0);

        await WriteAsync(browser, HttpMethod.Delete, $"/api/v1/users/{id}", admin);

        Assert.Equal(0, await CountAsync(connectionString, "OpenIddictTokens", subject));
        Assert.Equal(0, await CountAsync(connectionString, "OpenIddictAuthorizations", subject));
        Assert.Equal(0, await CountAsync(connectionString, "Users", "1 = 1"));
    }

    // Reads the payload as JSON, since the token library hides whether a claim was written as a string or an array.
    private static List<string?> RoleClaim(string accessToken)
    {
        var payload = JsonDocument.Parse(Base64UrlEncoder.Decode(accessToken.Split('.')[1])).RootElement;

        Assert.True(payload.TryGetProperty("role", out var role), payload.ToString());
        Assert.Equal(JsonValueKind.Array, role.ValueKind);

        return Strings(role);
    }

    private Task<int> CountAsync(string connectionString, string table, string filter) =>
        database.ScalarAsync<int>(connectionString, $"SELECT COUNT(*) FROM {database.Quote(table)} WHERE {filter}");
}

public sealed class PostgreSqlUserAdminApiTests(PostgreSqlFixture database)
    : UserAdminApiTests(database);

public sealed class SqlServerUserAdminApiTests(SqlServerFixture database)
    : UserAdminApiTests(database);
