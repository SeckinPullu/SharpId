using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Authorization;
using SharpId.Domain.Entities;

namespace SharpId.Application.UnitTests;

public sealed class AuthorizationServiceTests
{
    private const string ClientId = "web";
    private const string ConsentId = "consent-1";

    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Scopes = [StandardScopes.OpenId, StandardScopes.Email];

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IClientDirectory _clients = Substitute.For<IClientDirectory>();
    private readonly IConsentStore _consents = Substitute.For<IConsentStore>();
    private readonly User _user = TestUsers.With("Ada", "Lovelace");

    public AuthorizationServiceTests()
    {
        _users.FindByIdAsync(_user.Id, Arg.Any<CancellationToken>()).Returns(_user);

        // NSubstitute would otherwise answer an empty string, which reads as a remembered consent.
        _consents.FindAsync(default, default!, default!, default).ReturnsForAnyArgs((string?)null);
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
        var decision = await AuthorizeAsync(Request() with { Session = null, PromptNone = true });

        Assert.Equal(AuthorizationErrors.LoginRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
        Assert.False(decision.EndSession);
    }

    [Fact]
    public async Task A_session_of_an_inactive_user_ends_and_asks_for_sign_in()
    {
        _user.Deactivate();

        var decision = await AuthorizeAsync(Request());

        Assert.Equal(new SignInRequired { EndSession = true }, decision);
        await _clients.DidNotReceiveWithAnyArgs().FindAsync(default!, Cancellation);
    }

    [Fact]
    public async Task A_session_of_a_deleted_user_ends_even_without_prompting()
    {
        var decision = await AuthorizeAsync(Request() with { Session = new UserSession(Guid.NewGuid(), Now), PromptNone = true });

        Assert.Equal(AuthorizationErrors.LoginRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
        Assert.True(decision.EndSession);
    }

    [Fact]
    public async Task Prompt_login_asks_for_sign_in_while_keeping_the_session()
    {
        var decision = await AuthorizeAsync(Request() with { PromptLogin = true });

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
            Session = new UserSession(_user.Id, Now.AddMinutes(-7)),
            MaxAge = TimeSpan.FromSeconds(maxAgeSeconds),
        };

        var decision = await AuthorizeAsync(request);

        Assert.Equal(approved, decision is AuthorizationApproved);
        Assert.Equal(!approved, decision is SignInRequired);
    }

    [Fact]
    public async Task Max_age_asks_for_sign_in_when_the_sign_in_time_is_unknown()
    {
        var decision = await AuthorizeAsync(Request() with { Session = new UserSession(_user.Id, null), MaxAge = TimeSpan.FromHours(1) });

        Assert.IsType<SignInRequired>(decision);
    }

    [Fact]
    public async Task An_unknown_or_unsupported_client_is_rejected()
    {
        _clients.FindAsync(ClientId, Arg.Any<CancellationToken>()).Returns((ClientInfo?)null);

        var decision = await AuthorizeAsync(Request());

        Assert.Equal(AuthorizationErrors.UnauthorizedClient, Assert.IsType<AuthorizationRejected>(decision).Error);
    }

    [Fact]
    public async Task An_implicit_client_is_approved_without_consent()
    {
        UseClient(ConsentType.Implicit);

        var decision = await AuthorizeAsync(Request() with { PromptConsent = true });

        Assert.Null(Assert.IsType<AuthorizationApproved>(decision).Grant.ConsentId);
        await _consents.DidNotReceiveWithAnyArgs().FindAsync(default, default!, default!, Cancellation);
        await _consents.DidNotReceiveWithAnyArgs().GrantAsync(default, default!, default!, Cancellation);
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
        Assert.Equal(UserClaims.For(_user, Scopes), grant.IdentityClaims);
    }

    [Fact]
    public async Task An_explicit_client_without_consent_shows_the_scopes_to_approve()
    {
        var decision = await AuthorizeAsync(Request());

        var consent = Assert.IsType<ConsentRequired>(decision);
        Assert.Equal("Web App", consent.ClientDisplayName);
        Assert.Equal([StandardScopes.Describe(StandardScopes.OpenId), StandardScopes.Describe(StandardScopes.Email)], consent.Scopes);
    }

    [Fact]
    public async Task A_promptless_request_needing_consent_is_rejected_with_consent_required()
    {
        var decision = await AuthorizeAsync(Request() with { PromptNone = true });

        Assert.Equal(AuthorizationErrors.ConsentRequired, Assert.IsType<AuthorizationRejected>(decision).Error);
    }

    [Fact]
    public async Task Prompt_consent_shows_the_consent_page_despite_a_remembered_consent()
    {
        RememberConsent();

        var decision = await AuthorizeAsync(Request() with { PromptConsent = true });

        Assert.IsType<ConsentRequired>(decision);
        await _consents.DidNotReceiveWithAnyArgs().FindAsync(default, default!, default!, Cancellation);
    }

    [Fact]
    public async Task Granting_consent_records_it_and_approves_under_it()
    {
        _consents.GrantAsync(_user.Id, ClientId, Scopes, Arg.Any<CancellationToken>()).Returns(ConsentId);

        var decision = await CreateService().GrantConsentAsync(Request(), Cancellation);

        Assert.Equal(ConsentId, Assert.IsType<AuthorizationApproved>(decision).Grant.ConsentId);
    }

    [Fact]
    public async Task Granting_consent_for_an_inactive_user_ends_the_session_instead()
    {
        _user.Deactivate();

        var decision = await CreateService().GrantConsentAsync(Request(), Cancellation);

        Assert.Equal(new SignInRequired { EndSession = true }, decision);
        await _consents.DidNotReceiveWithAnyArgs().GrantAsync(default, default!, default!, Cancellation);
    }

    [Fact]
    public async Task Userinfo_returns_sub_and_the_claims_of_the_granted_scopes()
    {
        var claims = await CreateService().GetUserInfoAsync(_user.Id, [StandardScopes.OpenId, StandardScopes.Profile], Cancellation);

        Assert.Equal([new UserClaim("sub", _user.Id.ToString()), .. UserClaims.For(_user, [StandardScopes.Profile])], claims);
    }

    [Fact]
    public async Task Userinfo_refuses_an_inactive_user()
    {
        _user.Deactivate();

        Assert.Null(await CreateService().GetUserInfoAsync(_user.Id, Scopes, Cancellation));
    }

    [Fact]
    public void Signing_out_is_silent_only_when_the_hint_names_the_signed_in_user()
    {
        var userId = Guid.NewGuid();

        Assert.True(AuthorizationService.CanSignOutSilently(userId, userId.ToString()));
        Assert.False(AuthorizationService.CanSignOutSilently(userId, Guid.NewGuid().ToString()));
        Assert.False(AuthorizationService.CanSignOutSilently(userId, null));
        Assert.False(AuthorizationService.CanSignOutSilently(null, userId.ToString()));
    }

    private AuthorizationRequest Request() => new()
    {
        ClientId = ClientId,
        Scopes = Scopes,
        Session = new UserSession(_user.Id, Now.AddMinutes(-1)),
    };

    private Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request) =>
        CreateService().AuthorizeAsync(request, Cancellation);

    private void UseClient(ConsentType consentType) =>
        _clients.FindAsync(ClientId, Arg.Any<CancellationToken>()).Returns(new ClientInfo(ClientId, "Web App", consentType));

    private void RememberConsent() =>
        _consents.FindAsync(_user.Id, ClientId, Scopes, Arg.Any<CancellationToken>()).Returns(ConsentId);

    private AuthorizationService CreateService() =>
        new(_users, _clients, _consents, new FixedTimeProvider(Now), NullLogger<AuthorizationService>.Instance);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
