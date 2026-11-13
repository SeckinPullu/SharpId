using FluentValidation;

namespace SharpId.Application.Users;

public sealed record EmailAvailabilityRequest(string? Email);

internal sealed class EmailAvailabilityRequestValidator : AbstractValidator<EmailAvailabilityRequest>
{
    public EmailAvailabilityRequestValidator() => RuleFor(request => request.Email).ValidEmail();
}
