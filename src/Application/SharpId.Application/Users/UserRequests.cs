using FluentValidation;

namespace SharpId.Application.Users;

/// <summary>A user an admin creates; without a password the user cannot sign in until one is set.</summary>
public sealed record CreateUserRequest
{
    public string? Email { get; init; }

    public string? Password { get; init; }

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? PhoneNumber { get; init; }
}

/// <summary>The full replacement of a user's email and profile; a left-out value clears it.</summary>
public sealed record UpdateUserRequest
{
    public string? Email { get; init; }

    public string? FirstName { get; init; }

    public string? LastName { get; init; }

    public string? PhoneNumber { get; init; }
}

public sealed record SetPasswordRequest(string? Password);

internal sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();
        RuleFor(request => request.Password).NewPassword().When(request => request.Password is not null);
        RuleFor(request => request.FirstName).PersonName("First name");
        RuleFor(request => request.LastName).PersonName("Last name");
        RuleFor(request => request.PhoneNumber).PhoneNumber();
    }
}

internal sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(request => request.Email).ValidEmail();
        RuleFor(request => request.FirstName).PersonName("First name");
        RuleFor(request => request.LastName).PersonName("Last name");
        RuleFor(request => request.PhoneNumber).PhoneNumber();
    }
}

internal sealed class SetPasswordRequestValidator : AbstractValidator<SetPasswordRequest>
{
    public SetPasswordRequestValidator() => RuleFor(request => request.Password).NewPassword();
}
