using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Authorization;
using SharpId.Application.ClientMetadata;
using SharpId.Application.Scopes;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class AuthorizationServiceTests
{
    private const string ClientId = "web";
    private const string ConsentId = "consent-1";
    private const string Resource = "https://mcp.example.com/mcp";

    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Scopes = [StandardScopes.OpenId, StandardScopes.Email];

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IClientDirectory _clients = Substitute.For<IClientDirectory>();
    private readonly IConsentStore _consents = Substitute.For<IConsentStore>();
    private readonly IScopeDirectory _scopes = Substitute.For<IScopeDirectory>();
    private readonly IMetadataClientStore _metadataClients = Substitute.For<IMetadataClientStore>();
    private readonly User _user = TestUsers.With("Ada", "Lovelace");

    public AuthorizationServiceTests()
    {
        _users.FindWithRolesAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);

        // NSubstitute would otherwise answer an empty string, which reads as a remembered consent.
        _consents.FindAsync(default, default!, default!, default, default).ReturnsForAnyArgs((string?)null);
        UseClient(ConsentType.Explicit);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_without_a_session_asks_the_user_to_sign_in()
    {
        var decision = await AuthorizeAsync(Request() with { Session = null });

        Assert.Equal(new SignInRequired(), decision);
    }

    [Fact]
    public async Task A_promptless_request_without_a_session_is_rejected_with_login_required()
    {
        var decision = await AuthorizeAsync(Request() with { Session = null, Prompts = new(None: true, Login: false, Consent: false) });

        Assert.Equal(AuthorizationErrors.LoginRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
        Assert.False(decision.EndSession);
    }

    [Fact]
    public async Task A_session_from_before_a_password_change_ends_and_asks_for_sign_in()
    {
        UseClient(ConsentType.Implicit);
        var request = Request();
        _user.SetPassword("new-hash");

        var decision = await AuthorizeAsync(request);

        Assert.Equal(new SignInRequired { EndSession = true }, decision);
    }

    [Fact]
    public async Task A_promptless_request_from_a_stale_session_is_rejected_and_ends_it()
    {
        var request = Request() with { Prompts = new(None: true, Login: false, Consent: false) };
        _user.SetPassword("new-hash");

        var decision = await AuthorizeAsync(request);

        Assert.Equal(AuthorizationErrors.LoginRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
        Assert.True(decision.EndSession);
    }

    [Fact]
    public async Task Consent_from_a_stale_session_is_not_recorded()
    {
        var request = Request();
        _user.SetPassword("new-hash");

        var decision = await CreateService().GrantConsentAsync(request, Cancellation);

        Assert.Equal(new SignInRequired { EndSession = true }, decision);
        await _consents.DidNotReceiveWithAnyArgs().GrantAsync(default, default!, default!, default, Cancellation);
    }

    [Fact]
    public async Task A_rehashed_password_keeps_the_session()
    {
        UseClient(ConsentType.Implicit);
        var request = Request();
        _user.UpgradePasswordHash("stronger-hash");

        Assert.IsType<AuthorizationApproved>(await AuthorizeAsync(request));
    }

    [Fact]
    public async Task A_session_of_an_inactive_user_ends_and_asks_for_sign_in()
    {
        _user.Deactivate();

        var decision = await AuthorizeAsync(Request());

        Assert.Equal(new SignInRequired { EndSession = true }, decision);
    }

    [Fact]
    public async Task A_session_of_a_deleted_user_ends_even_without_prompting()
    {
        var decision = await AuthorizeAsync(Request() with { Session = new UserSession(Guid.NewGuid(), Now, "stamp"), Prompts = new(None: true, Login: false, Consent: false) });

        Assert.Equal(AuthorizationErrors.LoginRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
        Assert.True(decision.EndSession);
    }

    [Fact]
    public async Task Prompt_login_asks_for_sign_in_while_keeping_the_session()
    {
        var decision = await AuthorizeAsync(Request() with { Prompts = new(None: false, Login: true, Consent: false) });

        Assert.Equal(new SignInRequired(), decision);
    }

    [Theory]
    [InlineData(600, true)]
    [InlineData(300, false)]
    public async Task Max_age_asks_for_sign_in_once_the_session_is_older(int maxAgeSeconds, bool approved)
    {
        UseClient(ConsentType.Implicit);
        var request = Request() with
        {
            Session = new UserSession(_user.Id, Now.AddMinutes(-7), _user.SecurityStamp),
            MaxAge = TimeSpan.FromSeconds(maxAgeSeconds),
        };

        var decision = await AuthorizeAsync(request);

        Assert.Equal(approved, decision is AuthorizationApproved);
        Assert.Equal(!approved, decision is SignInRequired);
    }

    [Fact]
    public async Task Max_age_asks_for_sign_in_when_the_sign_in_time_is_unknown()
    {
        var decision = await AuthorizeAsync(Request() with { Session = new UserSession(_user.Id, null, _user.SecurityStamp), MaxAge = TimeSpan.FromHours(1) });

        Assert.IsType<SignInRequired>(decision);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unknown_or_unsupported_client_is_rejected_before_asking_for_sign_in(bool signedIn)
    {
        _clients.FindAsync(ClientId, Arg.Any<CancellationToken>()).Returns((ClientInfo?)null);

        var decision = await AuthorizeAsync(Request() with { Session = signedIn ? new UserSession(_user.Id, Now, _user.SecurityStamp) : null });

        Assert.Equal(AuthorizationErrors.UnauthorizedClient, Assert.IsType<AuthorizationRejected>(decision).Error);
        await _users.DidNotReceiveWithAnyArgs().FindWithRolesAsync(default, Cancellation);
    }

    [Fact]
    public async Task An_implicit_client_is_approved_without_consent()
    {
        UseClient(ConsentType.Implicit);

        var decision = await AuthorizeAsync(Request() with { Prompts = new(None: false, Login: false, Consent: true) });

        Assert.Null(Assert.IsType<AuthorizationApproved>(decision).Grant.ConsentId);
        await _consents.DidNotReceiveWithAnyArgs().FindAsync(default, default!, default!, default, Cancellation);
        await _consents.DidNotReceiveWithAnyArgs().GrantAsync(default, default!, default!, default, Cancellation);
    }

    [Fact]
    public async Task An_explicit_client_with_a_remembered_consent_is_approved_under_it()
    {
        RememberConsent();

        var decision = await AuthorizeAsync(Request());

        var grant = Assert.IsType<AuthorizationApproved>(decision).Grant;
        Assert.Equal(ConsentId, grant.ConsentId);
        Assert.Equal(_user.Id, grant.UserId);
        Assert.Equal(Scopes, grant.Scopes);
        Assert.Equal(Now.AddMinutes(-1), grant.AuthenticatedAt);
        Assert.Equal(UserClaims.For(_user, Scopes), grant.Claims.IdentityClaims);
        Assert.Empty(grant.Claims.Roles);
    }

    [Fact]
    public async Task The_grant_carries_how_the_session_was_authenticated()
    {
        RememberConsent();

        var password = Assert.IsType<AuthorizationApproved>(await AuthorizeAsync(Request())).Grant;
        var session = Request().Session! with { Amr = AuthenticationMethods.PasswordAndRecoveryCode };
        var recovery = Assert.IsType<AuthorizationApproved>(await AuthorizeAsync(Request() with { Session = session })).Grant;

        Assert.Equal(["pwd"], password.Amr);
        Assert.Equal(["pwd", "mfa"], recovery.Amr);
    }

    [Fact]
    public async Task An_explicit_client_without_consent_shows_the_scopes_to_approve()
    {
        var decision = await AuthorizeAsync(Request());

        var consent = Assert.IsType<ConsentRequired>(decision);
        Assert.Equal("Web App", consent.ClientDisplayName);
        Assert.Equal(
            [new ConsentScope(StandardScopes.OpenId, null, null, Standard: true), new ConsentScope(StandardScopes.Email, null, null, Standard: true)],
            consent.Scopes);
        await _scopes.DidNotReceiveWithAnyArgs().FindAsync(default!, Cancellation);
    }

    [Fact]
    public async Task The_consent_page_shows_a_stored_scope_with_its_display_name_and_description()
    {
        string[] scopes = [StandardScopes.OpenId, "orders.read", "gone"];
        _scopes.FindAsync("orders.read", Arg.Any<CancellationToken>())
            .Returns(new ScopeInfo("orders.read", "Orders", "Read your orders"));

        var decision = await AuthorizeAsync(Request() with { Scopes = scopes });

        Assert.Equal(
            [
                new ConsentScope(StandardScopes.OpenId, null, null, Standard: true),
                new ConsentScope("orders.read", "Orders", "Read your orders", Standard: false),
                new ConsentScope("gone", null, null, Standard: false),
            ],
            Assert.IsType<ConsentRequired>(decision).Scopes);
    }

    [Fact]
    public async Task A_promptless_request_needing_consent_is_rejected_with_consent_required()
    {
        var decision = await AuthorizeAsync(Request() with { Prompts = new(None: true, Login: false, Consent: false) });

        Assert.Equal(AuthorizationErrors.ConsentRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
    }

    [Fact]
    public async Task Prompt_consent_shows_the_consent_page_despite_a_remembered_consent()
    {
        RememberConsent();

        var decision = await AuthorizeAsync(Request() with { Prompts = new(None: false, Login: false, Consent: true) });

        Assert.IsType<ConsentRequired>(decision);
        await _consents.DidNotReceiveWithAnyArgs().FindAsync(default, default!, default!, default, Cancellation);
    }

    [Fact]
    public async Task Granting_consent_records_it_and_approves_under_it()
    {
        _consents.GrantAsync(_user.Id, ClientId, Scopes, null, Arg.Any<CancellationToken>()).Returns(ConsentId);

        var decision = await CreateService().GrantConsentAsync(Request(), Cancellation);

        Assert.Equal(ConsentId, Assert.IsType<AuthorizationApproved>(decision).Grant.ConsentId);
    }

    [Fact]
    public async Task A_consent_for_no_resource_or_another_one_does_not_cover_a_resource()
    {
        RememberConsent();
        _consents.FindAsync(_user.Id, ClientId, Scopes, "https://other.example.com/mcp", Arg.Any<CancellationToken>()).Returns(ConsentId);

        Assert.IsType<ConsentRequired>(await AuthorizeAsync(Request() with { Resource = Resource }));
    }

    [Fact]
    public async Task Consent_is_recorded_and_found_for_the_requested_resource()
    {
        _consents.GrantAsync(_user.Id, ClientId, Scopes, Resource, Arg.Any<CancellationToken>()).Returns(ConsentId);
        _consents.FindAsync(_user.Id, ClientId, Scopes, Resource, Arg.Any<CancellationToken>()).Returns(ConsentId);
        var request = Request() with { Resource = Resource };

        var granted = await CreateService().GrantConsentAsync(request, Cancellation);

        Assert.Equal(ConsentId, Assert.IsType<AuthorizationApproved>(granted).Grant.ConsentId);
        Assert.Equal(ConsentId, Assert.IsType<AuthorizationApproved>(await AuthorizeAsync(request)).Grant.ConsentId);
    }

    [Fact]
    public async Task Granting_consent_for_an_inactive_user_ends_the_session_instead()
    {
        _user.Deactivate();

        var decision = await CreateService().GrantConsentAsync(Request(), Cancellation);

        Assert.Equal(new SignInRequired { EndSession = true }, decision);
        await _consents.DidNotReceiveWithAnyArgs().GrantAsync(default, default!, default!, default, Cancellation);
    }

    [Fact]
    public async Task Userinfo_returns_sub_and_the_claims_of_the_granted_scopes()
    {
        var claims = await CreateService().GetUserInfoAsync(_user.Id, [StandardScopes.OpenId, StandardScopes.Profile], Cancellation);

        Assert.Equal([new UserClaim("sub", _user.Id.ToString("D")), .. UserClaims.For(_user, [StandardScopes.Profile])], claims);
    }

    [Fact]
    public async Task Userinfo_refuses_an_inactive_user()
    {
        _user.Deactivate();

        Assert.Null(await CreateService().GetUserInfoAsync(_user.Id, Scopes, Cancellation));
    }

    [Fact]
    public async Task Consent_for_a_registered_client_names_no_origin()
    {
        var decision = await AuthorizeAsync(Request() with { RedirectUri = "https://app.example.com/callback" });

        Assert.Null(Assert.IsType<ConsentRequired>(decision).Origin);
    }

    [Theory]
    [InlineData("http://localhost:3118/callback", "localhost", true, "http://localhost/callback", "http://127.0.0.1/callback")]
    [InlineData("https://app.example.com/callback", "app.example.com", false, "https://app.example.com/callback", "http://localhost/callback")]
    [InlineData("https://bücher.example/callback", "xn--bcher-kva.example", false, "https://bücher.example/callback")]
    [InlineData(null, "app.example.com", false, "https://app.example.com/callback")]
    public async Task Consent_for_a_metadata_client_shows_its_stored_name_and_the_hosts(
        string? requested, string redirectHost, bool loopbackOnly, params string[] redirectUris)
    {
        const string clientId = "https://client.example.com/oauth/client-metadata";
        _clients.FindAsync(clientId, Arg.Any<CancellationToken>()).Returns(new ClientInfo(clientId, "Older Name", ConsentType.Explicit));
        _metadataClients.FindAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(new StoredMetadataClient(new ClientMetadataDocument("Example Assistant", redirectUris, IsNative: true), Now, Now));

        var decision = Assert.IsType<ConsentRequired>(await AuthorizeAsync(Request() with { ClientId = clientId, RedirectUri = requested }));

        Assert.Equal("Example Assistant", decision.ClientDisplayName);
        Assert.Equal(new MetadataClientOrigin("client.example.com", redirectHost, loopbackOnly), decision.Origin);
    }

    private AuthorizationRequest Request() => new()
    {
        ClientId = ClientId,
        Scopes = Scopes,
        Session = new UserSession(_user.Id, Now.AddMinutes(-1), _user.SecurityStamp),
    };

    private Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request) =>
        CreateService().AuthorizeAsync(request, Cancellation);

    private void UseClient(ConsentType consentType) =>
        _clients.FindAsync(ClientId, Arg.Any<CancellationToken>()).Returns(new ClientInfo(ClientId, "Web App", consentType));

    private void RememberConsent() =>
        _consents.FindAsync(_user.Id, ClientId, Scopes, null, Arg.Any<CancellationToken>()).Returns(ConsentId);

    private AuthorizationService CreateService() =>
        new(_users, _clients, _consents, _scopes, _metadataClients, new FixedTimeProvider(Now), NullLogger<AuthorizationService>.Instance);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
