using SharpId.Application.Authorization;

namespace SharpId.Application.UnitTests;

public sealed class UserClaimsTests
{
    [Fact]
    public void Openid_alone_releases_no_personal_data() =>
        Assert.Empty(UserClaims.For(TestUsers.With("Ada", "Lovelace", "+905551112233"), [StandardScopes.OpenId]));

    [Fact]
    public void Email_scope_releases_the_address_and_its_confirmation_state() =>
        Assert.Equal(
            [new("email", "ada@example.com"), new("email_verified", "false", UserClaimValueType.Boolean)],
            UserClaims.For(TestUsers.With(), [StandardScopes.OpenId, StandardScopes.Email]));

    [Fact]
    public void Profile_scope_releases_names_and_the_last_change() =>
        Assert.Equal(
            [
                new("given_name", "Ada"),
                new("family_name", "Lovelace"),
                new("name", "Ada Lovelace"),
                new("updated_at", "1793491200", UserClaimValueType.Integer),
            ],
            UserClaims.For(TestUsers.With("Ada", "Lovelace"), [StandardScopes.Profile]));

    [Fact]
    public void Profile_scope_skips_missing_names() =>
        Assert.Equal(
            [new("given_name", "Ada"), new("updated_at", "1793491200", UserClaimValueType.Integer)],
            UserClaims.For(TestUsers.With("Ada"), [StandardScopes.Profile]));

    [Fact]
    public void Phone_scope_releases_an_unverified_number() =>
        Assert.Equal(
            [new("phone_number", "+905551112233"), new("phone_number_verified", "false", UserClaimValueType.Boolean)],
            UserClaims.For(TestUsers.With(phoneNumber: "+905551112233"), [StandardScopes.Phone]));

    [Fact]
    public void Phone_scope_releases_nothing_without_a_number() =>
        Assert.Empty(UserClaims.For(TestUsers.With(), [StandardScopes.Phone]));
}
