using FluentValidation;

namespace SharpId.Application.Users;

/// <summary>The email and profile every user request carries.</summary>
public interface IUserProfileRequest
{
    string? Email { get; }

    string? FirstName { get; }

    string? LastName { get; }

    string? PhoneNumber { get; }
}

/// <summary>A user an admin creates; without a password the user cannot sign in until one is set.</summary>
public sealed record CreateUserRequest : IUserProfileRequest
{
    public string? Email { get; init; }

    public string? Password { get; init; }

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? PhoneNumber { get; init; }
}

/// <summary>The full replacement of a user's email and profile; a left-out value clears it.</summary>
public sealed record UpdateUserRequest : IUserProfileRequest
{
    public string? Email { get; init; }

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? PhoneNumber { get; init; }
}

public sealed record SetPasswordRequest(string? Password);

internal sealed class UserProfileValidator : AbstractValidator<IUserProfileRequest>
{
    public static UserProfileValidator Instance { get; } = new();

    public UserProfileValidator()
    {
        RuleFor(request => request.Email).ValidEmail();
        RuleFor(request => request.FirstName)
            .PersonName("First name", UserErrors.Keys.FirstNameTooLong, UserErrors.Keys.FirstNameControlCharacters);
        RuleFor(request => request.LastName)
            .PersonName("Last name", UserErrors.Keys.LastNameTooLong, UserErrors.Keys.LastNameControlCharacters);
        RuleFor(request => request.PhoneNumber).PhoneNumber();
    }
}

internal sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        Include(UserProfileValidator.Instance);
        RuleFor(request => request.Password).NewPassword().When(request => request.Password is not null);
    }
}

internal sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator() => Include(UserProfileValidator.Instance);
}

internal sealed class SetPasswordRequestValidator : AbstractValidator<SetPasswordRequest>
{
    public SetPasswordRequestValidator() => RuleFor(request => request.Password).NewPassword();
}
