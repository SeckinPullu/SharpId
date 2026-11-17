using SharpId.Application.Users;

namespace SharpId.Application.UnitTests;

public sealed class UserRequestValidatorTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_without_a_password_or_profile_is_valid() =>
        Assert.Empty(await ErrorsAsync(new CreateUserRequest { Email = "ada@example.com" }));

    [Fact]
    public async Task A_given_password_follows_the_registration_policy() =>
        Assert.Contains(nameof(CreateUserRequest.Password), await ErrorsAsync(new CreateUserRequest { Email = "ada@example.com", Password = "weak" }));

    [Fact]
    public async Task Every_unmet_password_rule_is_reported_at_once()
    {
        var result = await new SetPasswordRequestValidator().ValidateAsync(new SetPasswordRequest("abcdefgh"), Cancellation);

        Assert.Equal(3, result.Errors.Count);
    }

    [Theory]
    [InlineData("+905551234567")]
    [InlineData("+12025550123")]
    [InlineData(" ")]
    public async Task International_phone_numbers_or_blanks_are_valid(string phone) =>
        Assert.Empty(await ErrorsAsync(new CreateUserRequest { Email = "ada@example.com", PhoneNumber = phone }));

    [Theory]
    [InlineData("05551234567")]
    [InlineData("+0555123")]
    [InlineData("+90 555 123 45 67")]
    [InlineData("+9055512345678901")]
    public async Task Other_phone_numbers_are_rejected(string phone) =>
        Assert.Contains(nameof(CreateUserRequest.PhoneNumber), await ErrorsAsync(new CreateUserRequest { Email = "ada@example.com", PhoneNumber = phone }));

    [Fact]
    public async Task Names_are_at_most_100_characters() =>
        Assert.Contains(nameof(CreateUserRequest.FirstName), await ErrorsAsync(new CreateUserRequest { Email = "ada@example.com", FirstName = new string('a', 101) }));

    [Fact]
    public async Task Names_cannot_hold_control_characters() =>
        Assert.Contains(nameof(CreateUserRequest.LastName), await ErrorsAsync(new CreateUserRequest { Email = "ada@example.com", LastName = "Love\nlace" }));

    [Fact]
    public async Task An_update_needs_an_email()
    {
        var result = await new UpdateUserRequestValidator().ValidateAsync(new UpdateUserRequest { FirstName = "Ada" }, Cancellation);

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UpdateUserRequest.Email));
    }

    private static async Task<List<string>> ErrorsAsync(CreateUserRequest request) =>
        [.. (await new CreateUserRequestValidator().ValidateAsync(request, Cancellation)).Errors.Select(error => error.PropertyName)];
}
